using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

public partial class WindowStationIsland : StationIsland
{
    private const float CoastalSprayCeiling = 3f;
    private const float RockLodBias = 0.05f;
    private const string WetReceiver = "coastal_wet_receiver";
    private const string PorchPavingName = "PorchApproach";
    private PackedScene _rockCollision;
    [Export] public TerrainLayout TerrainLayout { get; set; }
    [Export] public ShaderMaterial CliffStone { get; set; }
    [Export] public GroundSurface Ground { get; set; }
    [Export] public GroundSurface Timber { get; set; }
    [Export] public GDScript Structures { get; set; }
    [Export(PropertyHint.File, "*.scn")] public string RockCollisionFile { get; set; } = "";
    [Export] public PackedScene RockShadows { get; set; }
    [Export] public PackedScene RockSections { get; set; }
    public GDictionary Layout { get; private set; }
    public Transform3D TowerPose { get; private set; }
    internal MeshInstance3D PorchPaving => GetNode<MeshInstance3D>("StationStructures/" + PorchPavingName);

    public override void _EnterTree()
    {
        if (Layout != null) return;
        ValidateSources();
        using var reader = new ReviewLayout();
        Layout = reader.Read(TerrainLayout.SourceFile);
        var summit = Layout["summit_route"].AsVector3Array();
        TowerPose = WindowTowerAccess.Pose(Layout["tower"].AsVector3(), summit[^1]);
        BuildGeology();
        if (!GetNode<TerrainSkylight>("TerrainSkylight").Baking)
            BuildRockSections();
        Structures.Call("build_watch_station", this, Layout, CliffStone, TowerPose * WindowTowerAccess.PorchLanding);
        var site = GetNode<Node3D>("StationStructures");
        site.SetMeta("lighthouse_route", WindowTowerAccess.ToLantern(summit, TowerPose));
        BindWalkingSurfaces(site);
        AddCaveAcoustics(site);
    }

    public override void _Ready()
    {
        foreach (MeshInstance3D cliff in GetNode("Geology").GetChildren())
            WindowRockSections.For(cliff)?.BindSkylight(cliff);
    }

    private void BuildRockSections()
    {
        var geology = GetNode<Node3D>("Geology");
        var baked = RockSections.Instantiate<Node3D>();
        try
        {
            foreach (Node3D group in baked.GetChildren())
                WindowRockSections.Attach(geology.GetNode<MeshInstance3D>(new NodePath(group.Name.ToString())), group);
        }
        finally { baked.Free(); }
    }

    private void ValidateSources()
    {
        ArgumentNullException.ThrowIfNull(CliffStone);
        ArgumentNullException.ThrowIfNull(Ground);
        ArgumentNullException.ThrowIfNull(Timber);
        ArgumentNullException.ThrowIfNull(Structures);
        ArgumentNullException.ThrowIfNull(TerrainLayout);
        ArgumentNullException.ThrowIfNull(RockShadows);
        ArgumentNullException.ThrowIfNull(RockSections);
        if (!CliffStone.ResourceLocalToScene)
            throw new InvalidOperationException("Each moving island requires a scene-local stone material.");
    }

    private void AddCaveAcoustics(Node3D site)
    {
        var route = Layout["cave_route"].AsVector3Array();
        if (route.Length < 2) throw new InvalidOperationException("The acoustic cave requires its surveyed route.");
        site.AddChild(new AcousticZone
        {
            Name = "CaveAcoustics", Room = AcousticRoom.Cave, Priority = 1,
            Position = route[route.Length / 2] + Vector3.Up * 1.15f, HalfExtents = new Vector3(3.2f, 1.65f, 3.2f)
        });
    }

    protected override IEnumerable<ShaderMaterial> ReflectiveStoneMaterials()
    {
        yield return CliffStone;
        // The sea replaces submerged rock materials with a wet-film instance during binding.
        foreach (MeshInstance3D cliff in GetNode("Geology").GetChildren())
            if (cliff.IsInGroup(WetReceiver)) yield return (ShaderMaterial)cliff.MaterialOverride;
    }

    private void BuildGeology()
    {
        var geology = GetNode<Node3D>("Geology");
        // Hold the bake so concurrent islands can reuse its collision shape resources.
        _rockCollision = LoadRockCollision();
        WindowGeology.BuildWithCollision(geology, Layout["rocks"].AsGodotArray<GDictionary>(), CliffStone, _rockCollision);
        foreach (MeshInstance3D cliff in geology.GetChildren())
        {
            cliff.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            cliff.LodBias = RockLodBias;
            cliff.AddToGroup("sea_reflection_occluder");
            if (cliff.Mesh.GetAabb().Position.Y < CoastalSprayCeiling)
                cliff.AddToGroup(WetReceiver);
            var body = cliff.GetChildren().OfType<StaticBody3D>().Single();
            body.AddToGroup("island_walkable");
            body.SetMeta("ground_surface", Ground);
        }
        AddChild(RockShadows.Instantiate<Node3D>());
    }

    private PackedScene LoadRockCollision()
    {
        if (string.IsNullOrEmpty(RockCollisionFile) || !ResourceLoader.Exists(RockCollisionFile)) return null;
        return GD.Load<PackedScene>(RockCollisionFile)
            ?? throw new InvalidOperationException($"Cannot load the WATCH collision bake {RockCollisionFile}.");
    }

    private void BindWalkingSurfaces(Node3D site)
    {
        foreach (StaticBody3D body in site.FindChildren("*", "StaticBody3D", true, false))
            body.SetMeta("ground_surface", body.GetParent().Name == "StationWalk" ? Timber : Ground);
        foreach (var path in new[] { "ShoreFootpath", "SummitPath", "TidalPassage", PorchPavingName, "TidalRefugeRock" })
            site.GetNode<MeshInstance3D>(path).AddToGroup("window_stone_path");
        var landing = site.GetNode<MeshInstance3D>("StationWalk");
        landing.AddToGroup("rain_deck");
        landing.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        landing.AddToGroup(WaveBarrierGeometry.ImpactGroup);
    }
}
