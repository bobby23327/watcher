using Godot;
using System;
using System.Collections.Generic;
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
    private const string LandmarkPath = "LighthouseLandmark";
    private const string Porch = "LighthouseSite/Lighthouse/EntryPorch";
    private const string PorchCollision = Porch + "/PorchFittings/ChairAndThreshold";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private readonly HashSet<ulong> _attachmentFrames = [];
    private bool _startedWithoutAreas;
    private bool _attachmentsOverlapped;
    private bool _summitDetailsDeferred;
    private bool _quartersDetailsDeferred;
    private ulong _quartersPhysicsFrame;

    protected override async Task RunTest()
    {
        SceneChanged += InspectOpening;
        await OpenFromStartup();
        SceneChanged -= InspectOpening;
        Station.RegionActorAdded += ObserveRegion;
        NodeAdded += ObserveDetail;
        try
        {
            Require(_startedWithoutAreas, "F5 must install the harbour and lighthouse exterior with facilities deferred.");
            await VerifyPrefetchAtQuay();
            await VerifyCancelledSummitPreview();
            await VerifyLighthouseApproach();
            Require(Station.RequestFacility(WindowStationRegions.HabitatPath), "The remaining region mount must be available for entry.");
            await WaitForAreas();
            var models = Models(Station);
            Require(models.Length > 0, "The remote areas must supply their detailed geometry.");
            await WaitForDetails(models);
            Require(_summitDetailsDeferred && _quartersDetailsDeferred && !_attachmentsOverlapped,
                "Cached lighthouse details, station regions, and storm fixtures must attach in separate frames.");
            GD.Print($"F5 restored summit collisions and optics, then attached {models.Length} details under the frame budget.");
        }
        finally
        {
            Station.RegionActorAdded -= ObserveRegion;
            NodeAdded -= ObserveDetail;
            await ClosePatrol();
        }
        await VerifyResidentMount();
        Quit();
    }

    private async Task VerifyResidentMount()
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
        await ToSignal(station, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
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

    private async Task VerifyCancelledSummitPreview()
    {
        Paused = true;
        var timer = Stopwatch.StartNew();
        try
        {
            while (!Station.HasNode("LighthouseAssets"))
            {
                if (timer.Elapsed > Timeout) throw new TimeoutException("The paused preview could not prepare the summit pack.");
                Station.AdvanceSummitPreview(Station.GlobalPosition);
                await ToSignal(this, SignalName.ProcessFrame);
            }
            Station.AdvanceSummitPreview(Station.GlobalPosition);
            Require(Station.Beacon == null, "The preview must stage the summit before it publishes the beacon.");
            Station.EndSummitPreview();
        }
        finally { Paused = false; }
        await ToSignal(this, SignalName.ProcessFrame);
        Require(!Station.HasNode("LighthouseAssets") && ResourceLoader.HasCached(WindowStationRegions.LighthouseAssetsPath) &&
            Station.GetNodeOrNull<InstancePlaceholder>(WindowStationRegions.SummitPath) != null,
            "Cancelling a staged preview must retain prefetch and keep the summit out of the live scene.");
    }

    private void InspectOpening()
    {
        if (CurrentScene is not Main game) return;
        _startedWithoutAreas = game.StreamStationRegions && game.Voyage.Boat.DeckExit != null &&
            !game.OpeningComplete && game.Station.HasNode("Harbour/SupplyJetty") &&
            game.Station.GetNodeOrNull<Node3D>(LandmarkPath) is { } landmark && landmark.IsVisibleInTree() &&
            game.Station.Beacon == null && !game.Station.HasNode("StormFixtures") &&
            OpeningPlaceholders.All(path => game.Station.GetNodeOrNull<InstancePlaceholder>(path) is { } area &&
                !ResourceLoader.HasCached(area.GetInstancePath()));
    }

    private async Task VerifyLighthouseApproach()
    {
        var island = (WindowStationIsland)Station.Coast.Island;
        var focus = island.ToGlobal(island.TowerPose.Origin);
        var signal = Station.BeaconSignal;
        var mount = Station.GetNode<InstancePlaceholder>(WindowStationRegions.SummitPath);
        int index = mount.GetIndex();
        Require(!Station.CanApproach(focus), "An unloaded porch must hold approach until its collision is registered.");
        var timer = Stopwatch.StartNew();
        while (!Station.CanApproach(focus) || !Station.HasNode("StormFixtures"))
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Original summit collision and fixtures never streamed.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        var tower = Station.GetNode<WindowTowerSite>(WindowStationRegions.SummitPath);
        Require(tower.GetIndex() == index && Engine.GetPhysicsFrames() > _quartersPhysicsFrame,
            "The staged summit must keep its mount position and wait for the collision physics tick.");
        VerifySummit(tower, signal);
    }

    private void VerifySummit(WindowTowerSite tower, LighthouseSignal signal)
    {
        var nodes = tower.FindChildren("*", nameof(Node3D), true, false);
        using var nativeNodes = (Godot.Collections.Array)nodes;
        Require(!nodes.OfType<PorchPuddle>().Any() && Station.HasNode("Instruments/OuterLandingPuddle"),
            "The WATCH porch must stream without a puddle and the observation terrace must keep its basin.");
        Require(!Station.RequestFacility(WindowStationRegions.SummitPath), "The summit must no longer be pending.");
        Require(Station.GetNode<CollisionShape3D>(PorchCollision).Shape != null &&
            Station.Beacon == Station.RequireFixture<LighthouseBeacon>(Station.Coast.BeaconFixture) &&
            ReferenceEquals(signal, Station.BeaconSignal), "Summit installation must retain the collision shape and optical phase.");
        var landmark = Station.GetNodeOrNull<Node3D>(LandmarkPath);
        Require(landmark == null || !landmark.IsVisibleInTree(), "The original tower and the landmark must never be visible together.");
    }

    private void ObserveRegion(Node3D region)
    {
        ObserveAttachment();
        if (region is WindowTowerSite) _summitDetailsDeferred = CachedDetailsWereDeferred(region);
        if (region is not Quarters) return;
        _quartersPhysicsFrame = Engine.GetPhysicsFrames();
        _quartersDetailsDeferred = CachedDetailsWereDeferred(region);
    }

    private void ObserveDetail(Node child)
    {
        if (child.Name == StationDetailModel.ModelName && child.GetParent() is StationDetailModel) ObserveAttachment();
    }

    private void ObserveAttachment() => _attachmentsOverlapped |= !_attachmentFrames.Add(Engine.GetProcessFrames());

    private static bool CachedDetailsWereDeferred(Node region)
    {
        var details = Models(region);
        return details.Length > 0 && details.All(model => !model.IsLoaded && ResourceLoader.HasCached(model.ModelPath));
    }

    private async Task WaitForAreas()
    {
        var timer = Stopwatch.StartNew();
        while (OpeningPlaceholders.Any(path => Station.GetNodeOrNull<Node3D>(path) == null))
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

    private static StationDetailModel[] Models(Node root)
    {
        var nodes = root.FindChildren("*", nameof(Node3D), true, false);
        using var nativeNodes = (Godot.Collections.Array)nodes;
        return nodes.OfType<StationDetailModel>().ToArray();
    }
}
