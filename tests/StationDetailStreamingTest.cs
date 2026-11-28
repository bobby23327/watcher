using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class StationDetailStreamingTest : WatchStartupTest
{
    private static readonly string[] OpeningPlaceholders =
    [
        WindowStationRegions.SummitPath,
        WindowStationRegions.InstrumentsPath,
        WindowStationRegions.HabitatPath,
    ];
    private const string Porch = "LighthouseSite/Lighthouse/EntryPorch";
    private const string PorchCollision = Porch + "/PorchFittings/ChairAndThreshold";
    private const float SummitViewOffset = 32f;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private bool _startedWithoutAreas;

    protected override async Task RunTest()
    {
        SceneChanged += InspectOpening;
        await OpenFromStartup();
        SceneChanged -= InspectOpening;
        try
        {
            Require(_startedWithoutAreas, "F5 must open the quay and boat before reading the remote areas.");
            await VerifyPrefetchAtQuay();
            await ApproachSummit();
            Require(Station.RequestFacility(WindowStationRegions.InstrumentsPath) &&
                Station.RequestFacility(WindowStationRegions.HabitatPath), "The remaining region mounts must be available for entry.");
            await WaitForAreas();
            Require(Station.HasNode("StormFixtures"), "Storm equipment must bind after the summit and instruments arrive.");
            var models = Models(Station);
            Require(models.Length > 0, "The remote areas must supply their detailed geometry.");
            await WaitForDetails(models);
            GD.Print($"F5 opened the quay first and streamed {OpeningPlaceholders.Length + 1} island areas and {models.Length} detail models during patrol.");
        }
        finally { await ClosePatrol(); }
        VerifyResidentMount();
        Quit();
    }

    private void VerifyResidentMount()
    {
        const string path = WindowStationRegions.InstrumentsPath;
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        var placeholder = station.GetNode<InstancePlaceholder>(path);
        var instruments = GD.Load<PackedScene>(placeholder.GetInstancePath()).Instantiate<Instruments>();
        placeholder.Free();
        instruments.Name = path;
        station.AddChild(instruments);
        station.EnableRegionStreaming();
        Root.AddChild(station);
        Require(instruments.IsNodeReady() && station.Coast.SurveyRoots.Count(root => root == instruments) == 1 &&
            !station.RequestFacility(path),
            "An authored resident region must bind once and bypass the streaming queue.");
        Require(station.GetNodeOrNull<InstancePlaceholder>(WindowStationRegions.SummitPath) != null,
            "A resident region must not cause neighboring placeholders to mount.");
        station.GetNode<SurfaceRain>("SurfaceRain").Advance(station.Ocean.Conditions, 0f);
        station.QueueFree();
    }

    private async Task VerifyPrefetchAtQuay()
    {
        var habitat = Station.GetNode<InstancePlaceholder>(WindowStationRegions.HabitatPath);
        var timer = Stopwatch.StartNew();
        while (!ResourceLoader.HasCached(habitat.GetInstancePath()))
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Background prefetch did not read the coastal habitat.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        Require(Station.GetNode(WindowStationRegions.HabitatPath) == habitat,
            "Prefetching a distant area must leave its geometry out of the live scene.");
    }

    private void InspectOpening()
    {
        if (CurrentScene is not Main game) return;
        _startedWithoutAreas = game.StreamStationRegions && game.Voyage.Boat.DeckExit != null &&
            game.Station.HasNode("Harbour/SupplyJetty") &&
            !ResourceLoader.HasCached("res://world/quarters/quarters.tscn") &&
            OpeningPlaceholders.All(path => game.Station.GetNodeOrNull<InstancePlaceholder>(path) is { } area &&
                !ResourceLoader.HasCached(area.GetInstancePath()));
    }

    private async Task ApproachSummit()
    {
        var island = (WindowStationIsland)Station.Coast.Island;
        var focus = island.ToGlobal(island.TowerPose.Origin);
        var camera = new Camera3D { Current = true };
        Game.AddChild(camera);
        camera.GlobalPosition = focus + Vector3.Back * SummitViewOffset;
        var timer = Stopwatch.StartNew();
        while (Station.GetNodeOrNull<WindowTowerSite>(WindowStationRegions.SummitPath) == null)
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Approaching the summit did not activate the prefetched area.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        while (!Station.CanApproach(focus))
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("The summit never registered its collision.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(Station.GetNode<CollisionShape3D>(PorchCollision).Shape != null &&
            Station.Beacon == Station.RequireFixture<LighthouseBeacon>(Station.Coast.BeaconFixture),
            "Summit collision and beacon must activate on arrival.");
    }

    private async Task WaitForAreas()
    {
        var timer = Stopwatch.StartNew();
        while (OpeningPlaceholders.Append(WindowStationRegions.QuartersPath).Any(path => Station.GetNodeOrNull<Node3D>(path) == null))
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Station area streaming stalled.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private async Task WaitForDetails(StationDetailModel[] models)
    {
        var timer = Stopwatch.StartNew();
        int installed = models.Count(model => model.IsLoaded);
        while (installed < models.Length)
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Station detail streaming stalled.");
            await ToSignal(this, SignalName.ProcessFrame);
            int count = models.Count(model => model.IsLoaded);
            Require(count - installed <= 1, "The station attached more than one detail model in a frame.");
            installed = count;
        }
    }

    private static StationDetailModel[] Models(WatchStation station) =>
        station.FindChildren("*", "Node3D", true, false).OfType<StationDetailModel>().ToArray();
}
