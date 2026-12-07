using Godot;
using System;
using Watcher.Domain.Stations;

[GlobalClass]
public partial class WatchStation : Node3D
{
    public readonly record struct TerrainExposure(AirConditions Air, bool Sheltered);

    public enum SeaState
    {
        BlueHour = 0,
        Squall = 1,
        DeadCalm = 2,
    }

    [Signal]
    public delegate void WeatherChangedEventHandler(SeaState state);

    [Signal]
    public delegate void ShelterChangedEventHandler(bool sheltered);

    public const string FixtureKey = "fixture_id";
    [Export] public StationCoastBindings Coast { get; set; }
    [Export] public ResidentLighthouseBeacon ResidentBeacon { get; set; }
    [Export] public WeatherProcess InitialProcess { get; set; }
    private WeatherPreset? _initialPreset;
    private WeatherPreset? _pendingPreset;
    private bool? _pendingBeaconPower;
    [Export]
    public WeatherPreset InitialPreset
    {
        get => _initialPreset ?? WeatherPreset.SeaBreeze;
        set => _initialPreset = value;
    }
    public SeaState InitialWeather
    {
        get => (Coast?.WeatherSystem?.PreviewCatalog ?? WeatherPreviewCatalog.Standard).InitialSea(InitialPreset);
        set => InitialPreset = value.ToPreset();
    }
    public IslandClock Clock { get; private set; }
    public Weather Ocean { get; private set; }
    public TowerShelter Shelter { get; private set; }
    public SeaState Weather { get; private set; }
    public ExposureField Exposure { get; private set; }
    public MagneticFieldService MagneticField { get; }
    internal ImmersionAudio Audio => Coast.Soundscape.Audio;

    public WatchStation() => MagneticField = new(this);
    private ShipsClock _dial;
    private bool _initialized;
    private bool _listenerSheltered;
    private int _lastFoghornMinute = -1;
    private int _foghornElapsedMinutes;
    private bool _foghornBeaconPowered;
    private ulong _lastFoghornDaylightRevision;
    private readonly StationFixtures _fixtures = new();
    private VoyageStreaming _voyageCoasts;
    private StationDetailStreaming _details;
    internal bool KeepsLighthouseResident { get; private set; }
    private bool _loadOpeningDetails;
    private WindowStationRegions _regions;
    private Quarters _quarters;
    private Instruments _instruments;
    internal LighthouseBeacon Beacon { get; private set; }
    internal (float BasePower, float OverloadJitter) TowerGridPower { get; private set; } = (1f, 0f);
    internal LighthouseSignal BeaconSignal => Beacon?.Signal ?? ResidentBeacon?.Signal
        ?? throw new InvalidOperationException("The station requires a lighthouse signal.");
    internal bool BeaconPowered
    {
        get => BeaconSignal.Powered;
        set
        {
            if (Beacon != null) Beacon.Powered = value;
            else BeaconSignal.Powered = value;
            if (_initialized && IsNodeReady()) SyncFoghornBeaconPower(value);
        }
    }
    internal event Action SummitLoaded;
    internal event Action<float> FixtureVoltageSagChanged;
    internal void PublishFixtureVoltageSag(float sag) => FixtureVoltageSagChanged?.Invoke(sag);
    internal event Action<Node3D> RegionActorAdded;

    public void SetTowerGridPower(float basePower, float overloadJitter = 0f)
    {
        FixtureCircuit.ValidateGridPower(basePower, overloadJitter);
        TowerGridPower = (basePower, overloadJitter);
        if (basePower <= 0.001f && _wakeActive) CancelTowerWake();
        GetNodeOrNull<StormFixtures>("StormFixtures")?.ApplyTowerGridPower(basePower, overloadJitter);
        SyncHarbourDieselSteadyState();
    }

    public void SetBeaconPowered(bool powered)
    {
        if (!powered && _wakeActive) CancelTowerWake();
        if (_initialized) BeaconPowered = powered;
        else _pendingBeaconPower = powered;
    }

    internal bool StreamsRegions => _details != null;

    internal void EnableRegionStreaming() => _details ??= new(this);

    internal bool EnqueueDetail(StationDetailModel model)
    {
        if (_details == null || _loadOpeningDetails) return false;
        _details.Enqueue(model);
        return true;
    }

    public override void _EnterTree() => MagneticField.AttachToTree(GetTree());

    public override void _Ready()
    {
        SetProcess(false);
        if (!_initialized) InitializeStation();
        if (_pendingBeaconPower is { } powered)
        {
            _pendingBeaconPower = null;
            SetBeaconPowered(powered);
        }
        if (_pendingPreset is { } pending)
        {
            Ocean.ReplayPreview(pending);
            _pendingPreset = null;
        }
        Clock.BindEnvironment(this);
        Ocean.ApplyPorchWetness();
        AttachVoyageReceivers(_voyageCoasts);
        _foghornBeaconPowered = BeaconPowered;
        _foghornElapsedMinutes = 0;
        _lastFoghornMinute = Clock.StoryMinuteOfDay;
        _lastFoghornDaylightRevision = Clock.DaylightRevision;
        Clock.StoryMinuteChanged += OnStoryMinuteChanged;
        Clock.DaylightSunChanged += SyncSolarDirection;
        Ocean.CloudWallChanged += SyncBeaconCloudWall;
        Ocean.SeaChanged += PublishWeather;
        SyncDial(Clock.StoryMinuteOfDay);
        SyncSolarDirection(Clock.Daylight.SunDirection);
        PublishWeather(Ocean.CurrentWeather);
        SyncHarbourDieselSteadyState();
        SetProcess(true);
    }

    private void InitializeStation()
    {
        ArgumentNullException.ThrowIfNull(Coast);
        Coast.Validate(this);
        if (!Enum.IsDefined(InitialPreset)) throw new ArgumentOutOfRangeException(nameof(InitialPreset));
        Ocean = Coast.WeatherSystem;
        Clock = Ocean.Clock;
        Exposure = Coast.ExposureField;
        RefreshFixtureCatalog();
        Coast.BindSea(this, Ocean.Sea);
        BindAtmosphere();
        Coast.Soundscape.ListenTo(
            RequireFixture(Coast.BellFixture), RequireFixture(Coast.EngineFixture));
        if (InitialProcess != null) Ocean.PlayProcess(InitialProcess);
        else if (_initialPreset.HasValue) Ocean.SelectPreset(_initialPreset.Value);
        if (Coast.Island is WindowStationIsland island) InitializeRegions(island);
        else BindSummit();
        _initialized = true;
    }

    private void RefreshFixtureCatalog()
    {
        if (IndexFixtures() != Error.Ok)
            throw new InvalidOperationException($"Cannot initialize the fixture catalog at {GetPath()}.");
    }

    private void BindAtmosphere()
    {
        var survey = Coast.WindSurvey;
        var heights = survey.Heights;
        Ocean.Rain.BindShelters(Exposure);
        foreach (var drop in Ocean.Rain.DropMotion) Ocean.Wind.BindAirflowMaterial(drop);
        Ocean.Wind.BindObstacleMap(heights, GlobalTransform, survey.CellMeters);
        BindWindActors();
        Ocean.Birds.BindCoast(heights, this, survey.CellMeters);
        Ocean.Birds.BindAudio(Audio);
        SetNotifyTransform(true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && IsInsideTree() && _initialized)
            Ocean.Wind.SetCoastFrame(GlobalTransform);
    }

    public override void _ExitTree()
    {
        DisposeTowerWake();
        MagneticField.DetachFromTree(GetTree());
        _details?.Pause(GetTree());
        _regions?.Pause(GetTree());
        if (_initialized)
        {
            DetachVoyageReceivers();
            if (IsInstanceValid(Beacon)) Beacon.PowerChanged -= OnBeaconPowerChanged;
            Clock.StoryMinuteChanged -= OnStoryMinuteChanged;
            Clock.DaylightSunChanged -= SyncSolarDirection;
            Ocean.CloudWallChanged -= SyncBeaconCloudWall;
            Ocean.SeaChanged -= PublishWeather;
            _foghornElapsedMinutes = 0;
        }
        RequestReady();
    }

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        ArgumentNullException.ThrowIfNull(coasts);
        if (_voyageCoasts == coasts) return;
        if (!_initialized || _voyageCoasts != null || !coasts.IsInsideTree())
            throw new InvalidOperationException("Bind one live voyage streamer to an initialized station.");
        AttachVoyageReceivers(coasts);
        _voyageCoasts = coasts;
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        if (coasts == null || _voyageCoasts != coasts) return;
        DetachVoyageReceivers();
        _voyageCoasts = null;
    }

    private void AttachVoyageReceivers(VoyageStreaming coasts)
    {
        if (coasts == null || !IsInsideTree()) return;
        if (coasts.GetWorld3D() != GetWorld3D())
            throw new InvalidOperationException("The station and its voyage streamer must share a world.");
        Clock.BindVoyageCoasts(coasts);
        Ocean.BindVoyageCoasts(coasts);
        GetTree().NodeAdded += BindVoyageBuoy;
        foreach (Buoy buoy in GetTree().GetNodesInGroup(Buoy.OceanReceiverGroup))
            if (coasts.IsAncestorOf(buoy)) buoy.BindOcean(Ocean);
        if (coasts.IsInsideTree()) GetNodeOrNull<SceneWind>("SceneWind")?.BindAdditionalRoot(coasts);
    }

    private void BindVoyageBuoy(Node node)
    {
        if (node is Buoy buoy && _voyageCoasts?.IsAncestorOf(buoy) == true)
            buoy.BindOcean(Ocean);
    }

    private void DetachVoyageReceivers()
    {
        if (_voyageCoasts is not { } coasts) return;
        GetTree().NodeAdded -= BindVoyageBuoy;
        foreach (Buoy buoy in GetTree().GetNodesInGroup(Buoy.OceanReceiverGroup))
            if (coasts.IsAncestorOf(buoy)) buoy.UnbindOcean(Ocean);
        GetNodeOrNull<SceneWind>("SceneWind")?.UnbindAdditionalRoot(coasts);
        Ocean.UnbindVoyageCoasts(coasts);
        Clock.UnbindVoyageCoasts(coasts);
    }

    private void SyncBeaconCloudWall() => SyncSolarDirection(Clock.Daylight.SunDirection);

    private void OnStoryMinuteChanged(int minute)
    {
        SyncDial(minute);
        AdvanceLighthouseFoghorn(minute);
    }

    private void SyncDial(int minute) => _dial?.ShowTime(minute);

    private void OnBeaconPowerChanged(bool enabled)
    {
        if (_initialized && IsNodeReady()) SyncFoghornBeaconPower(enabled);
    }

    private void SyncFoghornBeaconPower(bool powered)
    {
        if (_foghornBeaconPowered == powered) return;
        _foghornBeaconPowered = powered;
        _foghornElapsedMinutes = 0;
        _lastFoghornMinute = Clock.StoryMinuteOfDay;
        _lastFoghornDaylightRevision = Clock.DaylightRevision;
        if (powered) Coast?.Soundscape?.EmitLighthouseFoghorn(BeaconWorldPosition);
    }

    private void AdvanceLighthouseFoghorn(int minute)
    {
        int previous = _lastFoghornMinute;
        _lastFoghornMinute = minute;
        if (Clock.DaylightRevision != _lastFoghornDaylightRevision)
        {
            _lastFoghornDaylightRevision = Clock.DaylightRevision;
            return;
        }
        if (previous < 0 || Clock.DaylightMode == DaylightMode.StoryHold || Clock.RateMultiplier <= 0d || !BeaconPowered)
            return;
        int advance = LighthouseFoghorn.ContinuousAdvanceMinutes(previous, minute);
        if (advance <= 0) return;
        _foghornElapsedMinutes += advance;
        if (_foghornElapsedMinutes < LighthouseFoghorn.WatchIntervalMinutes) return;
        _foghornElapsedMinutes %= LighthouseFoghorn.WatchIntervalMinutes;
        Coast?.Soundscape?.EmitLighthouseFoghorn(BeaconWorldPosition);
    }

    private void SyncSolarDirection(Vector3 direction)
    {
        if (Beacon is not { } beacon) return;
        beacon.SetExteriorDaylight(direction.Y, BeaconSkyTransmission(beacon.GlobalPosition));
    }

    internal float BeaconSkyTransmission(Vector3 at) => Ocean.CloudWallActive ? 1f - Ocean.CloudWallCoverAt(at) : 1f;

    public Error IndexFixtures() => _fixtures.Rebuild(this);

    public Node3D RequireFixture(StringName id) => RequireFixture<Node3D>(id);

    public T RequireFixture<T>(StringName id) where T : Node3D => _fixtures.Require<T>(Id(id));

    private static FixtureId Id(StringName value) =>
        new(value?.ToString() ?? throw new ArgumentNullException(nameof(value)));

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        return SetWeatherPreset(state.ToPreset());
    }

    public Error SetWeatherPreset(WeatherPreset preset)
    {
        if (!Enum.IsDefined(preset)) return Error.InvalidParameter;
        if (!IsNodeReady())
        {
            InitialProcess = null;
            InitialPreset = preset;
            if (_initialized) _pendingPreset = preset;
            return Error.Ok;
        }
        if (Ocean.CurrentProcess != null || preset != Ocean.Preset) Ocean.SelectPreset(preset);
        return Error.Ok;
    }

    private void PublishWeather(SeaState state)
    {
        Weather = state;
        _instruments?.SetWeather(state);
        _quarters?.SetWeather(state);
        if (_regions != null) Beacon?.SetWeather(state);
        EmitSignal(SignalName.WeatherChanged, (int)state);
    }

    public float SeaHeightAt(Vector2 worldXz)
    {
        return Ocean.SampleHeight(worldXz);
    }

    /// <summary>Samples local weather and solid cover at a world position during a physics frame.</summary>
    /// <remarks>Sheltered indicates full cover inside a designated station shelter volume.</remarks>
    public TerrainExposure SampleTerrainExposure(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        if (!_initialized || !IsInsideTree())
            throw new InvalidOperationException("The station must be ready to sample terrain exposure.");
        var air = Ocean.SampleAt(worldPosition);
        if (Exposure.Sample(worldPosition).Sheltered)
            return new(new(air.WindFromDegrees, 0f, 0f), true);
        var (wind, rain) = ExposureField.SampleTerrainAccess(GetWorld3D().DirectSpaceState, worldPosition, air);
        rain = Mathf.Min(rain, Exposure.OffshoreRainAccess(worldPosition, air));
        return new(new(air.WindFromDegrees, air.WindSpeed * wind, air.RainRate * rain), false);
    }

    public override void _Process(double delta)
    {
        MagneticField.AdvanceFallbackClock(delta);
        AdvanceTowerWake((float)delta);
        var listener = GetViewport().GetCamera3D();
        if (listener == null)
            return;
        var eye = listener.GlobalPosition;
        _regions?.Tick(eye, delta);
        _details?.Tick(eye, delta);
        var sheltered = Exposure.Sample(eye).Sheltered;
        if (sheltered != _listenerSheltered)
        {
            _listenerSheltered = sheltered;
            EmitSignal(SignalName.ShelterChanged, sheltered);
        }
    }
}
