using Godot;
using System;

[Tool]
[GlobalClass]
public partial class IslandClock : Node
{
    [Signal]
    public delegate void MinuteChangedEventHandler(int minuteOfDay);

    [Signal]
    public delegate void RateMultiplierChangedEventHandler(double multiplier);

    public event Action<Vector3> SolarDirectionChanged;

    public const float HoursPerDay = 24.0f;
    public const int MinutesPerHour = 60;
    public const float DaySeconds = 20.0f * 60.0f;
    public const double StandardRate = 1.0;
    public const double MaxRate = 20.0;
    private const float SolarNoon = 12f;
    private EnvironmentPlayback _environment;
    private Node _environmentRoot;
    private double _environmentSeconds;
    private LunarCycleMode _moonMode;
    public static readonly float Latitude = Mathf.DegToRad(61.0f);
    public static readonly float AutumnDeclination = Mathf.DegToRad(-8.0f);
    [Export(PropertyHint.Range, "0.0,23.99,0.01")]
    public float ArrivalHour { get; set; } = SolarNoon;
    [Export]
    public LunarCycleMode MoonMode
    {
        get => _moonMode;
        set => _moonMode = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public double Hour { get; private set; } = SolarNoon;
    public double RateMultiplier { get; private set; } = StandardRate;
    internal double PlaybackSeconds => _environment?.Seconds ?? _environmentSeconds;
    internal double SynodicPhaseRadians => LunarCycle.PhaseAt(PlaybackSeconds);
    public int MinuteOfDay => (int)(Hour * MinutesPerHour);
    private Vector3 _solarDirection = CelestialDirection(SolarNoon, AutumnDeclination);

    public override void _Ready()
    {
        ProcessPriority = -1;
        var status = SetHour(ArrivalHour);
        if (status != Error.Ok)
            throw new InvalidOperationException("Arrival hour must be within the solar day.");
        SetProcess(!Engine.IsEditorHint());
    }

    internal void BindEnvironment(Node root)
    {
        if (Engine.IsEditorHint() || (_environment != null && _environmentRoot == root)) return;
        DetachEnvironment();
        _environmentRoot = root;
        _environment = new EnvironmentPlayback(root, (float)RateMultiplier, _environmentSeconds);
    }

    public override void _EnterTree()
    {
        if (_environmentRoot == null) return;
        Callable.From(() =>
        {
            if (IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(_environmentRoot) &&
                _environmentRoot.IsAncestorOf(this)) BindEnvironment(_environmentRoot);
        }).CallDeferred();
    }

    public override void _ExitTree() => DetachEnvironment();

    private void DetachEnvironment()
    {
        if (_environment == null) return;
        _environmentSeconds = _environment.Seconds;
        _environment.Dispose();
        _environment = null;
    }

    public Error SetHour(double value)
    {
        if (!IsSolarHour(value)) return Error.InvalidParameter;
        if (Hour == value) return Error.Ok;
        var previous = MinuteOfDay;
        Hour = value;
        _solarDirection = CelestialDirection(Hour, AutumnDeclination);
        if (MinuteOfDay != previous)
            EmitSignal(SignalName.MinuteChanged, MinuteOfDay);
        SolarDirectionChanged?.Invoke(_solarDirection);
        return Error.Ok;
    }

    private static bool IsSolarHour(double hour) => double.IsFinite(hour) && hour >= 0 && hour < HoursPerDay;

    internal void RestoreVoyageClock(double hour, double playbackSeconds)
    {
        if (!double.IsFinite(playbackSeconds) || playbackSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
        if (!IsSolarHour(hour)) throw new ArgumentOutOfRangeException(nameof(hour));
        _environmentSeconds = playbackSeconds;
        _environment?.SetSeconds(playbackSeconds);
        SetHour(hour);
    }

    public Error SetRateMultiplier(double multiplier)
    {
        if (!double.IsFinite(multiplier) || multiplier < 0 || multiplier > MaxRate)
            return Error.InvalidParameter;
        if (multiplier == RateMultiplier) return Error.Ok;
        RateMultiplier = multiplier;
        _environment?.SetRate((float)multiplier);
        EmitSignal(SignalName.RateMultiplierChanged, multiplier);
        return Error.Ok;
    }

    public override void _Process(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        double elapsed = deltaSeconds * RateMultiplier;
        if (_environment != null) _environment.Advance(elapsed);
        else _environmentSeconds += elapsed;
        if (elapsed > 0) SetHour((Hour + elapsed * HoursPerDay / DaySeconds) % HoursPerDay);
    }

    public Vector3 SunDirection() => _solarDirection;

    public LunarObservation SampleMoon() => MoonMode == LunarCycleMode.Synodic
        ? LunarCycle.Observe(Hour, SynodicPhaseRadians, _solarDirection)
        : new(-_solarDirection, 1f, 1f, false);

    internal static Vector3 CelestialDirection(double hour, float declination, float rightAscensionOffset = 0f)
    {
        float hourAngle = Mathf.Tau * ((float)hour / HoursPerDay - 0.5f) - rightAscensionOffset;
        float equatorialRadius = Mathf.Cos(declination);
        float meridian = equatorialRadius * Mathf.Cos(hourAngle);
        float northPole = Mathf.Sin(declination);
        return new Vector3(-equatorialRadius * Mathf.Sin(hourAngle),
            meridian * Mathf.Cos(Latitude) + northPole * Mathf.Sin(Latitude),
            meridian * Mathf.Sin(Latitude) - northPole * Mathf.Cos(Latitude));
    }
}
