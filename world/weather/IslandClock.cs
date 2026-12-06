using Godot;
using System;
using Watcher.Domain.Environment;

[Tool]
[GlobalClass]
public partial class IslandClock : Node
{
    [Signal]
    public delegate void MinuteChangedEventHandler(int minuteOfDay);

    [Signal]
    public delegate void RateMultiplierChangedEventHandler(double multiplier);

    public event Action<Vector3> SolarDirectionChanged;

    public const float HoursPerDay = IslandTime.HoursPerDay;
    public const int MinutesPerHour = 60;
    public const float DaySeconds = 12.0f * 60.0f;
    public const double StandardRate = 1.0;
    public const double MaxRate = 20.0;
    private const float SolarNoon = 12f;
    private EnvironmentPlayback _environment;
    private Node _environmentRoot;
    private EnvironmentPlayback _voyageEnvironment;
    private VoyageStreaming _voyageCoasts;
    private double _environmentSeconds;
    private LunarCycleMode _moonMode;
    public static readonly float Latitude = Mathf.DegToRad(61.0f);
    public static readonly float AutumnDeclination = Mathf.DegToRad(-8.0f);
    private static readonly float NoonAltitude = Mathf.DegToRad(35f);
    private static readonly float NoonArcLift = NoonAltitude - (Mathf.Pi / 2f - Latitude + AutumnDeclination);
    private static readonly float HorizonHourCosine = -Mathf.Tan(Latitude) * Mathf.Tan(AutumnDeclination);
    [Export(PropertyHint.Range, "0.0,23.99,0.01")]
    public float ArrivalHour { get; set; } = SolarNoon;
    [Export]
    public LunarCycleMode MoonMode
    {
        get => _moonMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == _moonMode) return;
            _moonMode = value;
            RefreshDaylight(cut: true);
        }
    }
    public double Hour { get; private set; } = SolarNoon;
    public double RateMultiplier { get; private set; } = StandardRate;
    internal double PlaybackSeconds => _environmentSeconds;
    internal double SynodicPhaseRadians => LunarCycle.PhaseAt(PlaybackSeconds);
    public int MinuteOfDay => MinuteAt(Hour);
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
        _environment = CreatePlayback(root);
    }

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        ArgumentNullException.ThrowIfNull(coasts);
        if (_voyageCoasts == coasts) return;
        if (_voyageCoasts != null || !IsInsideTree() || !coasts.IsInsideTree() || coasts.GetTree() != GetTree())
            throw new InvalidOperationException("Bind one live voyage streamer to the station clock.");
        _voyageEnvironment = CreatePlayback(coasts);
        _voyageCoasts = coasts;
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        if (coasts == null || _voyageCoasts != coasts) return;
        _voyageEnvironment.Dispose();
        _voyageEnvironment = null;
        _voyageCoasts = null;
    }

    private EnvironmentPlayback CreatePlayback(Node root) =>
        new(root, (float)RateMultiplier, (float)_environmentSeconds);

    public override void _EnterTree()
    {
        if (_environmentRoot == null) return;
        Callable.From(() =>
        {
            if (IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(_environmentRoot) &&
                _environmentRoot.IsAncestorOf(this)) BindEnvironment(_environmentRoot);
        }).CallDeferred();
    }

    public override void _ExitTree()
    {
        ResetTimeHolds();
        RefreshDaylight(cut: true, notify: false);
        DetachEnvironment();
        UnbindVoyageCoasts(_voyageCoasts);
    }

    private void DetachEnvironment()
    {
        _environment?.Dispose();
        _environment = null;
    }

    public Error SetHour(double value)
    {
        if (!IsSolarHour(value)) return Error.InvalidParameter;
        if (Hour != value) UpdateHour(value, cut: true);
        return Error.Ok;
    }

    private void UpdateHour(double hour, bool cut)
    {
        var previous = MinuteOfDay;
        bool moved = Hour != hour;
        Hour = hour;
        if (moved) _solarDirection = CelestialDirection(Hour, AutumnDeclination);
        RefreshDaylight(cut);
        if (MinuteOfDay != previous) EmitSignal(SignalName.MinuteChanged, MinuteOfDay);
        if (moved) SolarDirectionChanged?.Invoke(_solarDirection);
    }

    private static bool IsSolarHour(double hour) => double.IsFinite(hour) && hour >= 0 && hour < HoursPerDay;

    internal static int MinuteAt(double hour)
    {
        int minute = Math.Min((int)(hour * MinutesPerHour), IslandTime.HoursPerDay * MinutesPerHour - 1);
        if (hour < minute / (double)MinutesPerHour) return minute - 1;
        if (hour >= (minute + 1) / (double)MinutesPerHour) return minute + 1;
        return minute;
    }

    internal static bool SupportsPlaybackSeconds(double seconds) => seconds >= 0d && float.IsFinite((float)seconds);

    public static float GameHoursForDuration(float realSeconds, double rateMultiplier = StandardRate)
    {
        if (!float.IsFinite(realSeconds) || realSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(realSeconds));
        if (!double.IsFinite(rateMultiplier) || rateMultiplier < 0d)
            throw new ArgumentOutOfRangeException(nameof(rateMultiplier));
        return (float)(realSeconds * rateMultiplier * HoursPerDay / DaySeconds);
    }

    internal float GameHoursFor(float realSeconds) => GameHoursForDuration(realSeconds, RateMultiplier);

    internal void RestoreVoyageClock(double hour, double playbackSeconds, IslandTime? story = null)
    {
        if (!SupportsPlaybackSeconds(playbackSeconds))
            throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
        if (!IsSolarHour(hour)) throw new ArgumentOutOfRangeException(nameof(hour));
        ResetTimeHolds();
        _storyTimeline.Restore(new(hour, LunarCycle.PhaseAt(playbackSeconds)), story);
        ApplyPlaybackSeconds(playbackSeconds);
        UpdateHour(hour, cut: true);
    }

    public Error SetRateMultiplier(double multiplier)
    {
        if (!double.IsFinite(multiplier) || multiplier < 0 || multiplier > MaxRate)
            return Error.InvalidParameter;
        if (multiplier == RateMultiplier) return Error.Ok;
        RateMultiplier = multiplier;
        _environment?.SetRate((float)multiplier);
        _voyageEnvironment?.SetRate((float)multiplier);
        EmitSignal(SignalName.RateMultiplierChanged, multiplier);
        return Error.Ok;
    }

    public override void _Process(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        double elapsed = deltaSeconds * RateMultiplier;
        ApplyPlaybackSeconds(_environmentSeconds + elapsed);
        if (elapsed > 0) UpdateHour((Hour + elapsed * HoursPerDay / DaySeconds) % HoursPerDay, cut: false);
    }

    private void ApplyPlaybackSeconds(double seconds)
    {
        if (!SupportsPlaybackSeconds(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        _environmentSeconds = seconds;
        var shaderSeconds = (float)seconds;
        _environment?.Synchronize(shaderSeconds);
        _voyageEnvironment?.Synchronize(shaderSeconds);
    }

    public Vector3 SunDirection() => _solarDirection;

    public LunarObservation SampleMoon() => ObserveMoon(Hour, _solarDirection);

    private LunarObservation ObserveMoon(double hour, Vector3 sun, double? phase = null) =>
        MoonMode == LunarCycleMode.Synodic
            ? LunarCycle.Observe(hour, phase ?? SynodicPhaseRadians, sun)
            : new(-sun, 1f, 1f, false);

    internal static Vector3 CelestialDirection(double hour, float declination, float rightAscensionOffset = 0f)
    {
        float solarHourAngle = Mathf.Tau * ((float)hour / HoursPerDay - 0.5f);
        // Tilt both orbits together above the coastal horizon, preserving rise, set and lunar elongation.
        float lift = NoonArcLift * Mathf.SmoothStep(HorizonHourCosine, 1f, Mathf.Cos(solarHourAngle));
        float latitude = Latitude - lift;
        float hourAngle = solarHourAngle - rightAscensionOffset;
        float equatorialRadius = Mathf.Cos(declination);
        float meridian = equatorialRadius * Mathf.Cos(hourAngle);
        float northPole = Mathf.Sin(declination);
        return new Vector3(-equatorialRadius * Mathf.Sin(hourAngle),
            meridian * Mathf.Cos(latitude) + northPole * Mathf.Sin(latitude),
            meridian * Mathf.Sin(latitude) - northPole * Mathf.Cos(latitude));
    }
}
