using Godot;
using System;

[GlobalClass]
public partial class WatchStation : Node3D
{
    public enum SeaState
    {
        BlueHour,
        Squall,
        DeadCalm,
    }

    [Signal]
    public delegate void WeatherChangedEventHandler(SeaState state);

    [Signal]
    public delegate void ShelterChangedEventHandler(bool sheltered);

    public const string FixtureKey = "fixture_id";
    [Export]
    public SeaState InitialWeather { get; set; } = SeaState.BlueHour;
    public IslandClock Clock { get; private set; }
    public Weather Ocean { get; private set; }
    public TowerShelter Shelter { get; private set; }
    public SeaState Weather;
    private bool _listenerSheltered = false;
    private Godot.Collections.Dictionary<StringName, Node3D> _fixtures = new();

    public override void _Ready()
    {
        Clock = GetNode<IslandClock>("Weather/Clock");
        Ocean = GetNode<Weather>("Weather");
        Shelter = GetNode<TowerShelter>("LighthouseSite/Shelter");
        var failure = IndexFixtures();
        if (failure != Error.Ok)
        {
            GD.PushError("Cannot initialize the station fixture catalog: " + failure.ToString());
            GetTree().Quit((int)failure);
            return;
        }
        GetNode<Soundscape>("Soundscape").ListenTo(RequireFixture("buoy_bell"), RequireFixture("diesel_engine"));
        GetNode<Harbour>("Harbour").ConfigureOcean(Ocean);
        GetNode<Surf>("Weather/Sea/Surf").BindRockFaces(
            GetNode<MeshInstance3D>("BasaltIsland/ColumnarBasalt"),
            GetNode<MeshInstance3D>("BasaltIsland/Satellite/ShatteredBasalt"));
        var dial = GetNode<ShipsClock>("LighthouseSite/Quarters/WatchRoom/ShipsClock");
        Clock.MinuteChanged += dial.ShowTime;
        dial.ShowTime(Clock.MinuteOfDay);
        Clock.MinuteChanged += SyncLampContrast;
        SyncLampContrast(Clock.MinuteOfDay);
        Weather = InitialWeather;
        EmitSignal(SignalName.WeatherChanged, (int)Weather);
    }

    private void SyncLampContrast(int _minute)
    {
        var beacon = (LighthouseBeacon)RequireFixture("lighthouse_beacon");
        beacon.SetSolarAltitude(Clock.SunDirection().Y);
    }

    public Error IndexFixtures()
    {
        Godot.Collections.Dictionary<StringName, Node3D> found = new();
        foreach (Node3D part in FindChildren("*", "Node3D", true, false))
        {
            if (!part.HasMeta(FixtureKey))
                continue;
            StringName id = (StringName)part.GetMeta(FixtureKey);
            if (id.IsEmpty || found.ContainsKey(id))
            {
                GD.PushError("Empty or repeated fixture_id at " + part.GetPath().ToString() + ": " + id.ToString());
                return Error.InvalidData;
            }
            found[id] = part;
        }
        _fixtures = found;
        return Error.Ok;
    }

    public Node3D RequireFixture(StringName id)
    {
        if (!_fixtures.ContainsKey(id))
            throw new InvalidOperationException(string.Format("Station has no fixture with id '{0}'.", id));
        return _fixtures[id];
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(typeof(SeaState), state))
            return Error.InvalidParameter;
        if (!IsNodeReady())
        {
            InitialWeather = state;
            return Error.Ok;
        }
        if (state == Weather)
            return Error.Ok;
        Weather = state;
        EmitSignal(SignalName.WeatherChanged, (int)Weather);
        return Error.Ok;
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
