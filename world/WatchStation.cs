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
    [Export] public WeatherProcess InitialProcess { get; set; }
    private WeatherPreset? _initialPreset;
    private WeatherPreset? _pendingPreset;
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
    private ShipsClock _dial;
    private FixtureId _beaconId;
    private bool _initialized;
    private bool _listenerSheltered;
    private readonly StationFixtures _fixtures = new();
    private StationDetailStreaming _details;

    internal void EnableDetailStreaming() => _details ??= new();

    internal bool EnqueueDetail(StationDetailModel model)
    {
        if (_details == null) return false;
        _details.Enqueue(model);
        return true;
    }

    public override void _Ready()
    {
        SetProcess(false);
        if (!_initialized) InitializeStation();
        if (_pendingPreset is { } pending)
        {
            Ocean.ReplayPreview(pending);
            _pendingPreset = null;
        }
        Clock.BindEnvironment(this);
        Clock.StoryMinuteChanged += _dial.ShowTime;
        Clock.DaylightSunChanged += SyncSolarDirection;
        Ocean.CloudWallChanged += SyncBeaconCloudWall;
        Ocean.SeaChanged += PublishWeather;
        _dial.ShowTime(Clock.StoryMinuteOfDay);
        SyncSolarDirection(Clock.Daylight.SunDirection);
        PublishWeather(Ocean.CurrentWeather);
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
        Shelter = Coast.PrimaryShelter;
        if (IndexFixtures() != Error.Ok)
            throw new InvalidOperationException($"Cannot initialize the fixture catalog at {GetPath()}.");
        _dial = Coast.ClockDial;
        _beaconId = Id(Coast.BeaconFixture);
        Ocean.BindOffshoreBeacon(_fixtures.Require<LighthouseBeacon>(_beaconId));
        Coast.BindSea(this, Ocean.Sea);
        BindAtmosphere();
        Coast.Soundscape.ListenTo(
            RequireFixture(Coast.BellFixture), RequireFixture(Coast.EngineFixture));
        if (InitialProcess != null) Ocean.PlayProcess(InitialProcess);
        else if (_initialPreset.HasValue) Ocean.SelectPreset(_initialPreset.Value);
        _initialized = true;
    }

    private void BindAtmosphere()
    {
        var survey = Coast.WindSurvey;
        var heights = survey.Heights;
        Ocean.Rain.BindShelters(Exposure);
        Ocean.Rain.BindMovingRoofs(Coast.MovingRainOccluders);
        Ocean.Rain.BindBeam(_fixtures.Require<LighthouseBeacon>(_beaconId).BeamScattering);
        foreach (var drop in Ocean.Rain.DropMotion) Ocean.Wind.BindAirflowMaterial(drop);
        Ocean.Wind.BindObstacleMap(heights, GlobalTransform, survey.CellMeters);
        Ocean.Wind.BindIsland(this, Coast.WindObstacle, survey.WakeRadius, survey.WakeHeight, Coast.LitterSources);
        Ocean.Birds.BindCoast(heights, this, survey.CellMeters);
        Ocean.Birds.RouteCalls(Coast.Soundscape.AmbienceBus);
        SetNotifyTransform(true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && IsInsideTree() && _initialized)
            Ocean.Wind.SetCoastFrame(GlobalTransform);
    }

    public override void _ExitTree()
    {
        _details?.Pause(GetTree());
        if (_initialized)
        {
            Clock.StoryMinuteChanged -= _dial.ShowTime;
            Clock.DaylightSunChanged -= SyncSolarDirection;
            Ocean.CloudWallChanged -= SyncBeaconCloudWall;
            Ocean.SeaChanged -= PublishWeather;
        }
        RequestReady();
    }

    private void SyncBeaconCloudWall() => SyncSolarDirection(Clock.Daylight.SunDirection);

    private void SyncSolarDirection(Vector3 direction)
    {
        var beacon = _fixtures.Require<LighthouseBeacon>(_beaconId);
        float transmission = Ocean.CloudWallActive ? 1f - Ocean.CloudWallCoverAt(beacon.GlobalPosition) : 1f;
        beacon.SetExteriorDaylight(direction.Y, transmission);
    }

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
        return new(new(air.WindFromDegrees, air.WindSpeed * wind, air.RainRate * rain), false);
    }

    public override void _Process(double delta)
    {
        var listener = GetViewport().GetCamera3D();
        if (listener == null)
            return;
        _details?.Tick(listener.GlobalPosition, delta);
        var sheltered = Exposure.Sample(listener.GlobalPosition).Sheltered;
        if (sheltered != _listenerSheltered)
        {
            _listenerSheltered = sheltered;
            EmitSignal(SignalName.ShelterChanged, sheltered);
        }
    }
}
