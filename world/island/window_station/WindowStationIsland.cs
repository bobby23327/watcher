using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

public partial class WindowStationIsland : StationIsland
{
    private const float CoastalSprayCeiling = 3f;
    private const string WetReceiver = "coastal_wet_receiver";
    [Export] public TerrainLayout TerrainLayout { get; set; }
    [Export] public ShaderMaterial CliffStone { get; set; }
    [Export] public GroundSurface Ground { get; set; }
    [Export] public GroundSurface Timber { get; set; }
    [Export] public GDScript Structures { get; set; }
    public GDictionary Layout { get; private set; }
    public Transform3D TowerPose { get; private set; }

    public override void _EnterTree()
    {
        if (Layout != null) return;
        ArgumentNullException.ThrowIfNull(CliffStone);
        ArgumentNullException.ThrowIfNull(Ground);
        ArgumentNullException.ThrowIfNull(Timber);
        ArgumentNullException.ThrowIfNull(Structures);
        ArgumentNullException.ThrowIfNull(TerrainLayout);
        if (!CliffStone.ResourceLocalToScene)
            throw new InvalidOperationException("Each moving island requires a scene-local stone material.");
        using var reader = new ReviewLayout();
        Layout = reader.Read(TerrainLayout.SourceFile);
        var summit = Layout["summit_route"].AsVector3Array();
        TowerPose = WindowTowerAccess.Pose(Layout["tower"].AsVector3(), summit[^1]);
        BuildGeology();
        Structures.Call("build_watch_station", this, Layout, CliffStone, TowerPose * WindowTowerAccess.PorchLanding);
        var site = GetNode<Node3D>("StationStructures");
        site.SetMeta("lighthouse_route", WindowTowerAccess.ToLantern(summit, TowerPose));
        BindWalkingSurfaces(site);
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
        using var rocks = new ReviewGeology();
        rocks.Build(geology, Layout["rocks"].AsGodotArray<GDictionary>(), CliffStone);
        foreach (MeshInstance3D cliff in geology.GetChildren())
        {
            cliff.AddToGroup("sea_reflection_occluder");
            if (cliff.Mesh.GetAabb().Position.Y < CoastalSprayCeiling)
                cliff.AddToGroup(WetReceiver);
            var body = cliff.GetChildren().OfType<StaticBody3D>().Single();
            body.AddToGroup("island_walkable");
            body.SetMeta("ground_surface", Ground);
        }
    }

    private void BindWalkingSurfaces(Node3D site)
    {
        foreach (StaticBody3D body in site.FindChildren("*", "StaticBody3D", true, false))
            body.SetMeta("ground_surface", body.GetParent().Name == "StationWalk" ? Timber : Ground);
        foreach (var path in new[] { "ShoreFootpath", "SummitPath", "TidalPassage", "PorchApproach", "TidalRefugeRock" })
            site.GetNode<MeshInstance3D>(path).AddToGroup("window_stone_path");
        var landing = site.GetNode<MeshInstance3D>("StationWalk");
        landing.AddToGroup("rain_deck");
        landing.AddToGroup(WaveBarrierGeometry.BarrierGroup);
    }
}
