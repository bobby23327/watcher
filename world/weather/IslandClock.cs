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

    public const float HoursPerDay = 24.0f;
    public const int MinutesPerHour = 60;
    public const float DaySeconds = 20.0f * 60.0f;
    public const double StandardRate = 1.0;
    public const double MaxRate = 20.0;
    private EnvironmentPlayback _environment;
    private Node _environmentRoot;
    private double _environmentSeconds;
    public static readonly float Latitude = Mathf.DegToRad(61.0f);
    public static readonly float AutumnDeclination = Mathf.DegToRad(-8.0f);
    [Export(PropertyHint.Range, "0.0,23.99,0.01")]
    public float ArrivalHour { get; set; } = 12.0f;
    public double Hour { get; private set; } = 12.0;
    public double RateMultiplier { get; private set; } = StandardRate;
    internal double PlaybackSeconds => _environment?.Seconds ?? _environmentSeconds;
    public int MinuteOfDay => (int)(Hour * MinutesPerHour);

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
        if (!double.IsFinite(value) || value < 0 || value >= HoursPerDay)
            return Error.InvalidParameter;
        var previous = MinuteOfDay;
        Hour = value;
        if (MinuteOfDay != previous)
        {
            EmitSignal(SignalName.MinuteChanged, MinuteOfDay);
        }
        return Error.Ok;
    }

    internal void RestoreVoyageClock(double hour, double playbackSeconds)
    {
        if (!double.IsFinite(playbackSeconds) || playbackSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
        if (SetHour(hour) != Error.Ok) throw new ArgumentOutOfRangeException(nameof(hour));
        _environmentSeconds = playbackSeconds;
        _environment?.SetSeconds(playbackSeconds);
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
        double elapsed = deltaSeconds * RateMultiplier;
        _environment?.Advance(elapsed);
        if (elapsed > 0) SetHour((Hour + elapsed * HoursPerDay / DaySeconds) % HoursPerDay);
    }

    public Vector3 SunDirection()
    {
        var angle = Mathf.Tau * ((float)Hour / HoursPerDay - 0.5f);
        var meridian = Mathf.Cos(AutumnDeclination) * Mathf.Cos(angle);
        var northPole = Mathf.Sin(AutumnDeclination);
        return new Vector3(-Mathf.Cos(AutumnDeclination) * Mathf.Sin(angle), meridian * Mathf.Cos(Latitude) + northPole * Mathf.Sin(Latitude), meridian * Mathf.Sin(Latitude) - northPole * Mathf.Cos(Latitude));
    }
}
