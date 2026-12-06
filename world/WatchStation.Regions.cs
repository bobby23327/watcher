using Godot;
using System;

public partial class WatchStation
{
    private bool _voyageResidentBeacon;
    private bool _stormFixturesPending;
    internal Func<MeshInstance3D, bool> VoyageWaveBarrierVisibility { private get; set; }

    private void InitializeRegions(WindowStationIsland island)
    {
        if (ResidentBeacon is { } resident)
        {
            resident.Bind(this, island);
            Ocean.BindOffshoreSignal(CaptureWatchOffshore);
        }
        _regions = new(this, island);
        _regions.ResolveRoots();
        if (_details == null) _regions.LoadAll();
        _ = BeaconSignal;
    }

    internal void PresentVoyageBeacon(bool detailed)
    {
        _voyageResidentBeacon = !detailed;
        if (detailed && IsInstanceValid(Beacon) && Beacon.IsInsideTree()) Beacon.RefreshOffshoreOptics();
    }

    internal bool IsWaveBarrierVisible(MeshInstance3D mesh) =>
        VoyageWaveBarrierVisibility?.Invoke(mesh) ?? mesh.IsVisibleInTree();

    private OffshoreBeam CaptureWatchOffshore(float seaLevel) => !_voyageResidentBeacon && Beacon != null
        ? Beacon.CaptureOffshore(seaLevel)
        : ResidentBeacon.CaptureOffshore(seaLevel);

    internal void PrepareOpeningLighthouse(PackedScene assets)
    {
        OpeningRegions().HoldOpening();
        KeepsLighthouseResident = true;
        _regions.LoadLighthouse(assets);
    }

    internal void PrepareOpeningLandmark(PackedScene scene)
    {
        OpeningRegions().HoldOpening();
        _regions.InstallLandmark(scene);
    }

    private WindowStationRegions OpeningRegions() => _details != null && _regions != null ? _regions
        : throw new InvalidOperationException("A streamed opening requires WATCH region mounts.");

    internal void FinishOpening() => _regions?.ReleaseOpening();

    internal Node3D CreateRegion(InstancePlaceholder mount, PackedScene scene, bool loadOpeningDetails)
    {
        _loadOpeningDetails = loadOpeningDetails;
        try { return mount.CreateInstance(true, scene) as Node3D; }
        finally { _loadOpeningDetails = false; }
    }

    internal bool CanApproach(Vector3 point) => _regions?.AllowApproach(point) ?? true;
    internal bool IsLighthouseApproach(Vector3 point) => _regions?.IsLighthouseApproach(point) == true;
    internal bool CanStreamDistantVoyage => _details == null || _regions?.HasPresentedQuay == true;
    internal bool RequestFacility(string path) => _regions?.RequestFacility(path) ?? false;

    internal bool SummitPreviewReady => Beacon != null &&
        (_regions?.Summit is not { } summit || _details?.HasPendingWithin(summit) != true);

    internal void EndSummitPreview() => _regions?.EndSummitPreview();

    internal void AdvanceSummitPreview(Vector3 eye)
    {
        if (Beacon == null)
        {
            if (_regions == null) throw new InvalidOperationException("The preview summit has no registered region.");
            _regions.AdvanceSummitPreview();
        }
        else if (_regions?.Summit is { } summit) _details?.Tick(eye, 0, summit);
    }

    internal void BindRegion(Node3D instance)
    {
        switch (instance)
        {
            case WindowTowerSite summit:
                BindWindowSummit(summit);
                break;
            case Quarters quarters:
                BindQuarters(quarters);
                break;
            case Instruments instruments:
                _instruments = instruments;
                instruments.SetWeather(Ocean.CurrentWeather);
                AddSurveyRoot(instruments);
                break;
            case { Name: var name } when name == "CoastalHabitat":
                Coast.LitterSources = [instance.GetNode<Node3D>("PineSites/LeePine"), instance.GetNode<Node3D>("PineSites/HeadlandPine")];
                BindWindActors();
                RegionActorAdded?.Invoke(instance);
                return;
            default:
                throw new InvalidOperationException($"Unrecognized WATCH area {instance.GetPath()}.");
        }
        RefreshFixtureCatalog();
        if (instance is WindowTowerSite) PublishSummit();
        RegionActorAdded?.Invoke(instance);
        SyncHarbourDieselSteadyState();
        QueueStormFixtures();
    }

    private void BindWindowSummit(WindowTowerSite summit)
    {
        Coast.PrimaryShelter = summit.GetNode<TowerShelter>("Shelter");
        Coast.LanternGlass = summit.GetNode<MeshInstance3D>("Lighthouse/LanternRoom/Glazing");
        Coast.WindObstacle = summit.GetNode<Marker3D>("TowerWake");
        Coast.MovingRainOccluders = [summit.GetNode<Node3D>("Lighthouse/EntryPorch/PorchDoor")];
        AddSurveyRoot(summit);
        BindWindActors();
        Ocean.Birds.BindSummit(summit.GetNode<GullPerchSource>("GalleryPerches"), Coast.WindObstacle);
    }

    private void BindQuarters(Quarters quarters)
    {
        _quarters = quarters;
        Coast.ClockDial = quarters.GetNode<ShipsClock>("WatchRoom/ShipsClock");
        BindDial();
        quarters.SetWeather(Ocean.CurrentWeather);
    }

    private void PublishSummit()
    {
        BindSummit();
        Beacon.SetWeather(Ocean.CurrentWeather);
        SyncDial(Clock.StoryMinuteOfDay);
        SyncSolarDirection(Clock.Daylight.SunDirection);
        SummitLoaded?.Invoke();
    }

    private void BindSummit()
    {
        Coast.ValidateSummit(this);
        Shelter = Coast.PrimaryShelter;
        if (_regions == null) BindDial();
        if (IsInstanceValid(Beacon)) Beacon.PowerChanged -= OnBeaconPowerChanged;
        Beacon = RequireFixture<LighthouseBeacon>(Coast.BeaconFixture);
        if (_regions != null && ResidentBeacon is { } resident)
        {
            resident.AttachOptics(Beacon, preserveResidentSignal: _details != null);
            Ocean.BindOffshoreBeacon(Beacon, CaptureWatchOffshore);
        }
        else Ocean.BindOffshoreBeacon(Beacon);
        Beacon.PowerChanged += OnBeaconPowerChanged;
        Ocean.Rain.BindMovingRoofs(Coast.MovingRainOccluders);
        Ocean.Rain.BindBeam(Beacon.BeamScattering);
        Ocean.Sea.GetNode<Spindrift>("Spindrift").BindGlass(Coast.LanternGlass);
    }

    private void BindDial()
    {
        Coast.ValidateClock(this);
        _dial = Coast.ClockDial;
        SyncDial(Clock.StoryMinuteOfDay);
    }

    private void BindWindActors()
    {
        var survey = Coast.WindSurvey;
        Ocean.Wind.BindIsland(this, Coast.WindObstacle, survey.WakeRadius, survey.WakeHeight, Coast.LitterSources);
    }

    private void QueueStormFixtures()
    {
        if (Beacon == null || _quarters == null || _instruments == null || HasNode("StormFixtures")) return;
        if (_details == null || KeepsLighthouseResident) AddStormFixtures();
        else _stormFixturesPending = true;
    }

    internal bool AdvanceStormFixtures()
    {
        if (!_stormFixturesPending) return false;
        if (RegionalStreamFrameBudget.TryClaim(this, RegionalStreamLane.StationRegion)) AddStormFixtures();
        return true;
    }

    private void AddStormFixtures()
    {
        var fixtures = new StormFixtures { Name = "StormFixtures" };
        AddChild(fixtures);
        _stormFixturesPending = false;
        RegionActorAdded?.Invoke(fixtures);
    }

    private void AddSurveyRoot(Node3D root) => Coast.SurveyRoots = [.. Coast.SurveyRoots, root];
}
