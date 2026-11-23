using Godot;
using System;

public partial class Soundscape : Node3D, IEnvironmentPlayback
{
    public const float MuffledLevel = -12.0f;
    public const float GainResponse = 1.1f;
    public static readonly Godot.Collections.Array<float> SurfDb = new() { -13.0f, -4.0f, -54.0f };
    public static readonly Godot.Collections.Array<float> WindDb = new() { -19.0f, -4.0f, -58.0f };
    public static readonly Godot.Collections.Array<float> BellDb = new() { -9.0f, -6.0f, -60.0f };
    private Node3D _bellMount;
    private Node3D _motorMount;
    private WatchStation.SeaState _state = WatchStation.SeaState.BlueHour;
    private float _wallLoss = 0.0f;
    [Export]
    public CoastalSubmersion Listener { get; set; }
    private ImmersionAudio _immersion;
    private AudioStreamPlayer _surf;
    private AudioStreamPlayer _wind;
    private AudioStreamPlayer3D _bell;
    private AudioStreamPlayer3D _diesel;
    public float EnvironmentRate
    {
        set => _surf.StreamPaused = _wind.StreamPaused = _bell.StreamPaused = _diesel.StreamPaused = value == 0;
    }

    public override void _Ready()
    {
        _immersion = GetNode<ImmersionAudio>("Immersion");
        _surf = GetNode<AudioStreamPlayer>("Surf");
        _wind = GetNode<AudioStreamPlayer>("Wind");
        _bell = GetNode<AudioStreamPlayer3D>("BuoyBell");
        _diesel = GetNode<AudioStreamPlayer3D>("Diesel");
        _surf.Bus = _wind.Bus = _bell.Bus = _diesel.Bus = _immersion.ExteriorBus;
        SetProcess(false);
    }

    public void ListenTo(Node3D bellMount, Node3D motorMount)
    {
        if (!(bellMount != null && motorMount != null))
            throw new InvalidOperationException("The soundscape requires bell and motor anchors.");
        _bellMount = bellMount;
        _motorMount = motorMount;
        _immersion.ListenTo(Listener);
        if (DisplayServer.GetName() == "headless")
            return;
        SetProcess(true);
        UpdateEmitters();
        _surf.Play();
        _wind.Play();
        _bell.Play();
        _diesel.Play();
    }

    private void UpdateEmitters()
    {
        _bell.GlobalPosition = _bellMount.GlobalPosition;
        _diesel.GlobalPosition = _motorMount.GlobalPosition;
    }

    public void SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown soundscape sea state.");
        _state = state;
    }

    public void SetSheltered(bool inside)
    {
        _wallLoss = inside ? MuffledLevel : 0.0f;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        UpdateEmitters();
        var blend = 1.0f - Mathf.Exp(-GainResponse * delta);
        _surf.VolumeDb = Mathf.Lerp(_surf.VolumeDb, SurfDb[(int)_state] + _wallLoss - 6.0f * _immersion.WaterMix, blend);
        _wind.VolumeDb = Mathf.Lerp(_wind.VolumeDb, WindLevelDb() + _wallLoss - 15.0f * _immersion.WaterMix, blend);
        _bell.VolumeDb = Mathf.Lerp(_bell.VolumeDb, BellDb[(int)_state] + _wallLoss, blend);
    }

    private float WindLevelDb()
    {
        var weather = Listener.Surface;
        if (weather.Preset != WeatherPreset.Mammatus) return WindDb[(int)_state];
        float gain = Mathf.DbToLinear(WindDb[(int)WatchStation.SeaState.Squall]) * weather.Conditions.WindSpeed / AirConditions.GaleSpeed;
        return Mathf.LinearToDb(Mathf.Clamp(gain, 0.0001f, 0.95f));
    }
}
