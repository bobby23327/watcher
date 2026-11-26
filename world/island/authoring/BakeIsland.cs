using Godot;
using System;
using Watcher.Domain.Routes;

public partial class BakeIsland : ResourceBake
{
    public const string Output = "res://world/island/meshes/";

    protected override void Bake()
    {
        if (OS.GetCmdlineUserArgs() is ["--mainland-vegetation"])
        {
            var mainland = new Geology();
            mainland.Build();
            WriteResource("vegetation", mainland.Dressing.Flora.Commit());
            Quit();
            return;
        }
        if (OS.GetCmdlineUserArgs().Length != 0) throw new ArgumentException("Expected no arguments or --mainland-vegetation.");
        var mainlandBed = BakeGeology();
        BakeRegionalWorks(mainlandBed);
        BakeCourt();
        var satelliteBed = BakeSatellite();
        BakeFlight("reef_steps", IslandRegions.ReefSteps, satelliteBed, 54017);
        BakeCoastalPaths(mainlandBed, satelliteBed);
        foreach (var plan in SiteLayout.Plans)
        {
            BakeRoute(plan, mainlandBed);
        }
        Quit();
    }

    public BedrockBearing BakeGeology()
    {
        var cliff = new Geology();
        cliff.Build();
        WriteResource("basalt_columns", cliff.Rock.Commit());
        var rock = cliff.Ground.Commit().CreateTrimeshShape();
        WriteResource("cliff_collision", rock);
        WriteResource("planting_caps", cliff.CrownSurface.Commit().CreateTrimeshShape());
        WriteResource("vegetation", cliff.Dressing.Flora.Commit());
        return new BedrockBearing(rock);
    }

    public BedrockBearing BakeSatellite()
    {
        var island = new SatelliteLandform();
        island.Build();
        WriteResource("satellite_columns", island.Cliff.Rock.Commit());
        var rock = island.Cliff.Ground.Commit().CreateTrimeshShape();
        WriteResource("satellite_cliff_collision", rock);
        WriteResource("satellite_vegetation", island.Cliff.Dressing.Flora.Commit());
        return new BedrockBearing(rock);
    }

    public void BakeCoastalPaths(BedrockBearing mainlandBed, BedrockBearing satelliteBed)
    {
        var approach = new CoastalSteps();
        approach.MainApproach(mainlandBed);
        WriteResource("main_bridge_approach", approach.Flight.Stairs.Commit());
        WriteResource("main_bridge_grade", approach.Flight.Ramp.Commit().CreateTrimeshShape());
        var trail = new CoastalSteps();
        trail.SatelliteTrail(satelliteBed);
        WriteResource("satellite_trail", trail.Flight.Stairs.Commit());
        WriteResource("satellite_grade", trail.Flight.Ramp.Commit().CreateTrimeshShape());
    }

    private void BakeRegionalWorks(BedrockBearing bed)
    {
        var sites = IslandRegions.Main.Sites;
        BakeFlight("harbour_steps", IslandRegions.HarbourSteps, bed, 89241);
        BakeWorks("harbour_service_yard", RegionWorks.BakePaving(sites["HarbourServiceYard"].Frame,
            sites["HarbourServiceYard"].Span, bed, 19329));
        BakeWorks("east_stone_terrace", RegionWorks.BakePaving(sites["EastStoneTerrace"].Frame,
            sites["EastStoneTerrace"].Span, bed, 60355));
        BakeWorks("bridge_overhang", RegionWorks.BakeOverhang(sites["BridgeOverhang"].Frame, bed));
    }

    private void BakeFlight(string label, Vector3[] route, BedrockBearing bed, int seed)
    {
        var flight = new Walkway();
        flight.BuildMasonry(route, seed, bed);
        WriteResource(label, flight.Stairs.Commit());
        WriteResource(label + "_collision", flight.Ramp.Commit().CreateTrimeshShape());
    }

    private void BakeWorks(string label, ArrayMesh mesh)
    {
        WriteResource(label, mesh);
        WriteResource(label + "_collision", mesh.CreateTrimeshShape());
    }

    public void BakeCourt()
    {
        var court = new TowerCourt();
        court.Build();
        WriteResource("tower_paving", court.Paving.Commit());
        WriteResource("tower_paving_collision", court.Collision.Commit().CreateTrimeshShape());
    }

    public void BakeRoute(RoutePlan plan, BedrockBearing bed)
    {
        var route = new Walkway();
        route.Build(plan, bed);
        var station = plan.Station;
        WriteResource(station + "_treads", route.Stairs.Commit());
        WriteResource(station + "_ramp", route.Ramp.Commit().CreateTrimeshShape());
        WriteResource(station + "_chain", route.Lines.Rail.Commit());
        WriteResource(station + "_guard", route.Lines.Guard.Commit().CreateTrimeshShape());
        WriteResource(station + "_cables", route.Lines.Cables.Commit());
    }

    public void WriteResource(string label, Resource value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var status = ResourceSaver.Save(value, Output + label + ".res", ResourceSaver.SaverFlags.Compress);
        if (status != Error.Ok)
            throw new InvalidOperationException(string.Format("Unable to bake {0}: {1}", label, status.ToString()));
    }
}
