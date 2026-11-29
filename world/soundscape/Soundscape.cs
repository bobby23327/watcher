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
    internal ImmersionAudio Audio => _immersion;
    internal StringName AmbienceBus => _immersion.AmbienceBus;
    private StormThunder _thunder;
    private AudioStreamPlayer _surf;
    private AudioStreamPlayer _wind;
    private const float MaxWindPan = 0.62f;
    private const float WindPanResponseSeconds = 0.85f;
    private AudioStreamPlayer _windward;
    private float _windwardGain;
    private AudioStreamPlayer3D _bell;
    private AudioStreamPlayer3D _diesel;
    public float EnvironmentRate
    {
        set => _surf.StreamPaused = _wind.StreamPaused = _windward.StreamPaused =
            _bell.StreamPaused = _diesel.StreamPaused = value == 0;
    }

    public override void _Ready()
    {
        _thunder = GetNode<StormThunder>("Thunder");
        _immersion = GetNode<ImmersionAudio>("Immersion");
        _surf = GetNode<AudioStreamPlayer>("Surf");
        _wind = GetNode<AudioStreamPlayer>("Wind");
        _windward = GetNode<AudioStreamPlayer>("Windward");
        _bell = GetNode<AudioStreamPlayer3D>("BuoyBell");
        _diesel = GetNode<AudioStreamPlayer3D>("Diesel");
        _surf.Bus = _wind.Bus = _bell.Bus = _diesel.Bus = _immersion.AmbienceBus;
        _windward.Bus = _immersion.WindBus;
        SetProcess(false);
    }

    public void ListenTo(Node3D bellMount, Node3D motorMount)
    {
        if (!(bellMount != null && motorMount != null))
            throw new InvalidOperationException("The soundscape requires bell and motor anchors.");
        _bellMount = bellMount;
        _motorMount = motorMount;
        _immersion.ListenTo(Listener);
        foreach (var node in GetParent().FindChildren("*", "AudioStreamPlayer3D", true, false))
            if (node is StrainVoice voice) voice.Bus = _immersion.AmbienceBus;
        _thunder.ListenTo(Listener.Surface, _immersion);
        if (DisplayServer.GetName() == "headless")
            return;
        SetProcess(true);
        UpdateEmitters();
        _surf.Play();
        _wind.Play();
        _windward.Play((float)_wind.Stream.GetLength() * 0.36f);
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
        _thunder.Sheltered = _immersion.Sheltered = inside;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        UpdateEmitters();
        var blend = 1.0f - Mathf.Exp(-GainResponse * delta);
        _surf.VolumeDb = Mathf.Lerp(_surf.VolumeDb, SurfDb[(int)_state] + _wallLoss - 6f * _immersion.WaterMix, blend);
        if (GetViewport().GetCamera3D() is Camera3D eye) MixWind(eye, delta);
        _bell.VolumeDb = Mathf.Lerp(_bell.VolumeDb, BellDb[(int)_state] + _wallLoss, blend);
    }

    internal void MixWind(Camera3D eye, float delta)
    {
        var weather = Listener.Surface;
        var pose = eye.GetCameraTransform();
        var wind = weather.SampleAt(pose.Origin).Wind;
        var upwind = new Vector3(-wind.Heading.X, 0, -wind.Heading.Y);
        float panBlend = 1f - Mathf.Exp(-delta / WindPanResponseSeconds);
        float pan = Mathf.Lerp(_immersion.WindPanner.Pan, MaxWindPan * upwind.Dot(pose.Basis.X), panBlend);
        _immersion.WindPanner.Pan = pan;
        float gale = Mathf.SmoothStep(HorizontalWind.FairSpeed, HorizontalWind.GaleSpeed, wind.Speed);
        float level = WindLevelDb(wind.Speed) + _wallLoss - 15f * _immersion.WaterMix;
        float exposed = (_wallLoss == 0 ? 1f : 0.15f) * (1f - _immersion.WaterMix);
        float gust = weather.GustAt(pose.Origin);
        float blend = 1f - Mathf.Exp(-GainResponse * delta);
        _wind.VolumeDb = Mathf.Lerp(_wind.VolumeDb, level - gale * exposed * 4.5f, blend);
        float rush = -13f + gale * (8f + 4f * (gust - 0.5f));
        _windwardGain = Mathf.Lerp(_windwardGain, Mathf.DbToLinear(level + rush) * exposed, blend);
        // Godot pans a mono stem with gains 1-pan and 1+pan. Normalize their summed power.
        _windward.VolumeLinear = _windwardGain / Mathf.Sqrt(1f + pan * pan);
    }

    private static float WindLevelDb(float speed)
    {
        float fair = WindDb[(int)WatchStation.SeaState.BlueHour];
        if (speed < HorizontalWind.FairSpeed)
            return Mathf.Lerp(WindDb[(int)WatchStation.SeaState.DeadCalm], fair, speed / HorizontalWind.FairSpeed);
        return Mathf.Lerp(fair, WindDb[(int)WatchStation.SeaState.Squall],
            Mathf.SmoothStep(HorizontalWind.FairSpeed, HorizontalWind.GaleSpeed, speed));
    }
}
