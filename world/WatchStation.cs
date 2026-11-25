using Godot;
using System;

[GlobalClass]
public partial class WatchStation : Node3D
{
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
    [Export] public WeatherProcess InitialProcess { get; set; }
    private WeatherPreset? _initialPreset;
    [Export]
    public WeatherPreset InitialPreset
    {
        get => _initialPreset ?? WeatherPreset.SeaBreeze;
        set => _initialPreset = value;
    }
    public SeaState InitialWeather { get => InitialPreset.InitialSea(); set => InitialPreset = value.ToPreset(); }
    public IslandClock Clock { get; private set; }
    public Weather Ocean { get; private set; }
    public TowerShelter Shelter { get; private set; }
    public SeaState Weather { get; private set; }
    private bool _listenerSheltered;
    private readonly StationFixtures _fixtures = new();

    public override void _Ready()
    {
        if (!Enum.IsDefined(InitialPreset))
            throw new ArgumentOutOfRangeException(nameof(InitialPreset));
        Ocean = GetNode<Weather>("Weather");
        Clock = Ocean.Clock;
        Shelter = GetNode<TowerShelter>("LighthouseSite/Shelter");
        Ocean.Rain.BindShelter(Shelter);
        var status = IndexFixtures();
        if (status != Error.Ok)
        {
            GetTree().Quit((int)status);
            throw new InvalidOperationException($"Cannot initialize the fixture catalog at {GetPath()}.");
        }
        BindCoast();
        BindClock();
        Clock.BindEnvironment(this);
        if (InitialProcess != null) Ocean.PlayProcess(InitialProcess);
        else if (_initialPreset.HasValue) Ocean.SelectPreset(_initialPreset.Value);
        Ocean.SeaChanged += PublishWeather;
        PublishWeather(Ocean.CurrentWeather);
    }

    private void BindCoast()
    {
        var island = GetNode<Island>("BasaltIsland");
        var sea = Ocean.GetNode<Ocean>("Sea");
        sea.BindWaveBarriers(this);
        island.GetNode<Strandline>("Littoral/ShingleAndWrack").BindOcean(sea);
        GetNode<OffshoreFlotsam>("OffshoreFlotsam").BindOcean(sea);
        var shelf = island.GetNode<MeshInstance3D>("Littoral/ContinentalShelf");
        sea.BindShelf((ShaderMaterial)shelf.MaterialOverride);
        var heights = GD.Load<Image>(WindEffects.ObstacleMapPath)
            ?? throw new InvalidOperationException("The wind obstacle survey is missing.");
        Ocean.Wind.BindObstacleMap(heights, GlobalTransform);
        Ocean.GetNode<Gulls>("Gulls").BindCoast(heights, GlobalTransform,
            GetNode<CollisionShape3D>("LighthouseSite/Lighthouse/IronGallery/Walkway/RingAndBalustrade"),
            island.GetNode<CollisionShape3D>("CliffCollision/CliffFacesAndCaps"),
            island.GetNode<CollisionShape3D>("Satellite/RockCollision/JointedCliffs"));
        Ocean.Wind.BindIsland(GetNode<Node3D>("LighthouseSite/Lighthouse"),
            island.GetNode<Node3D>("Woodland/PineSites/HollowPine/Pine"),
            island.GetNode<Node3D>("Woodland/PineSites/WestRidge/Pine"));
        GetNode<Soundscape>("Soundscape").ListenTo(RequireFixture("buoy_bell"), RequireFixture("diesel_engine"));
        GetNode<Harbour>("Harbour").ConfigureOcean(Ocean);
        GetNode<Surf>("Weather/Sea/Surf").BindRockFaces(
            GetNode<MeshInstance3D>("BasaltIsland/ColumnarBasalt"),
            GetNode<MeshInstance3D>("BasaltIsland/Satellite/ShatteredBasalt"));
        Ocean.BindSunlight(this);
        island.BindStoneReflections(sea.TerrainSurvey);
    }

    private void BindClock()
    {
        var dial = GetNode<ShipsClock>("LighthouseSite/Quarters/WatchRoom/ShipsClock");
        Clock.MinuteChanged += dial.ShowTime;
        dial.ShowTime(Clock.MinuteOfDay);
        Clock.MinuteChanged += SyncLampContrast;
        SyncLampContrast(Clock.MinuteOfDay);
    }

    private void SyncLampContrast(int _minute)
    {
        var beacon = RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        beacon.SetSolarAltitude(Clock.SunDirection().Y);
    }

    public Error IndexFixtures() => _fixtures.Rebuild(this);

    public Node3D RequireFixture(StringName id) => _fixtures.Require<Node3D>(id);

    public T RequireFixture<T>(StringName id) where T : Node3D => _fixtures.Require<T>(id);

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

    public override void _Process(double _delta)
    {
        var listener = GetViewport().GetCamera3D();
        if (listener == null)
            return;
        var sheltered = Shelter.Encloses(listener.GlobalPosition);
        if (sheltered != _listenerSheltered)
        {
            _listenerSheltered = sheltered;
            EmitSignal(SignalName.ShelterChanged, sheltered);
        }
    }
}
