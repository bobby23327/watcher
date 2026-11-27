using Godot;
using System;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

public partial class WindowStationIsland : StationIsland
{
    [Export(PropertyHint.File, "*.json")] public string LayoutFile { get; set; }
    [Export] public Material CliffStone { get; set; }
    [Export] public GroundSurface Ground { get; set; }
    [Export] public GDScript Structures { get; set; }
    public GDictionary Layout { get; private set; }
    public Transform3D TowerPose { get; private set; }

    public override void _EnterTree()
    {
        if (Layout != null) return;
        ArgumentNullException.ThrowIfNull(CliffStone);
        ArgumentNullException.ThrowIfNull(Ground);
        ArgumentNullException.ThrowIfNull(Structures);
        using var reader = new ReviewLayout();
        Layout = reader.Read(LayoutFile);
        var summit = Layout["summit_route"].AsVector3Array();
        TowerPose = WindowTowerAccess.Pose(Layout["tower"].AsVector3(), summit[^1]);
        BuildGeology();
        Structures.Call("build_watch_station", this, Layout, CliffStone, TowerPose * WindowTowerAccess.PorchLanding);
        var site = GetNode<Node3D>("StationStructures");
        site.SetMeta("lighthouse_route", WindowTowerAccess.ToLantern(summit, TowerPose));
        BindWalkingSurfaces(site);
    }

    private void BuildGeology()
    {
        var geology = GetNode<Node3D>("Geology");
        using var rocks = new ReviewGeology();
        rocks.Build(geology, Layout["rocks"].AsGodotArray<GDictionary>(), CliffStone);
        foreach (MeshInstance3D cliff in geology.GetChildren())
        {
            cliff.AddToGroup("sea_reflection_occluder");
            var body = cliff.GetChildren().OfType<StaticBody3D>().Single();
            body.AddToGroup("island_walkable");
            body.SetMeta("ground_surface", Ground);
        }
    }

    private void BindWalkingSurfaces(Node3D site)
    {
        foreach (StaticBody3D body in site.FindChildren("*", "StaticBody3D", true, false))
            body.SetMeta("ground_surface", Ground);
        foreach (var path in new[] { "ShoreFootpath", "SummitPath", "TidalPassage", "PorchApproach", "TidalRefugeRock" })
            site.GetNode<MeshInstance3D>(path).AddToGroup("window_stone_path");
        site.GetNode<MeshInstance3D>("StationWalk").AddToGroup("rain_deck");
    }
}
