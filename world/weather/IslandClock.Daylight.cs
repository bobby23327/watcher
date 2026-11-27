using Godot;
using System;
using Watcher.Domain.Environment;

public enum DaylightMode { FollowingStory, DeveloperPreview, StoryHold }

public readonly record struct DaylightSample(double Hour, Vector3 SunDirection, LunarObservation Moon)
{
    public int MinuteOfDay => IslandClock.MinuteAt(Hour);
}

public partial class IslandClock
{
    private readonly StoryTimeline _storyTimeline = new();
    private DaylightSample? _preview;
    private DaylightSample? _storyHoldLight;
    public IslandTime StoryTime => _storyTimeline.Read(ReadSimulationTime());
    public int StoryMinuteOfDay { get; private set; }
    public DaylightSample Daylight { get; private set; }
    public DaylightMode DaylightMode { get; private set; }
    internal ulong DaylightRevision { get; private set; }

    public event Action<int> StoryMinuteChanged;
    public event Action<Vector3> DaylightSunChanged;
    public event Action DaylightModeChanged;

    public IslandClock() => RefreshDaylight(cut: false, notify: false);

    public StoryTimeHold BeginStoryTimeHold() => HoldStoryHour(_storyTimeline.ReadHour(Hour));

    public StoryTimeHold BeginStoryTimeHold(TimeOnly time) => HoldStoryHour(SolarHour(time));

    private StoryTimeHold HoldStoryHour(double hour)
    {
        if (!IsNodeReady() || !IsInsideTree())
            throw new InvalidOperationException("The station clock must be ready to hold story time.");
        var hold = _storyTimeline.BeginHold(ReadSimulationTime(), hour, ReadSimulationTime, EndStoryHold);
        _storyHoldLight = SampleLight(hold.Time.Hour, hold.Time.LunarPhase);
        _preview = null;
        RefreshDaylight(cut: true);
        return hold;
    }

    private void EndStoryHold()
    {
        _storyHoldLight = null;
        RefreshDaylight(cut: true);
    }

    internal void PreviewDaylightAt(TimeOnly time)
    {
        if (_storyTimeline.IsHeld) throw new InvalidOperationException("The story event owns this station's daylight.");
        double hour = SolarHour(time);
        if (_preview is { } preview && preview.Hour == hour) return;
        _preview = SampleLight(hour, StoryTime.LunarPhase);
        RefreshDaylight(cut: true);
    }

    internal void ClearDaylightPreview()
    {
        if (!_preview.HasValue) return;
        _preview = null;
        RefreshDaylight(cut: true);
    }

    internal IslandTime? CaptureStoryContinuation()
    {
        var simulation = ReadSimulationTime();
        var running = _storyTimeline.ReadRunning(simulation);
        return running == simulation ? null : running;
    }

    private IslandTime ReadSimulationTime() => new(Hour, SynodicPhaseRadians);

    private static double SolarHour(TimeOnly time) => time.Ticks / (double)TimeSpan.TicksPerHour;

    private void ResetTimeHolds()
    {
        _storyTimeline.DiscardHold();
        _storyHoldLight = _preview = null;
    }

    private DaylightSample SampleLight(double hour, double? phase)
    {
        var sun = hour == Hour ? _solarDirection : CelestialDirection(hour, AutumnDeclination);
        return new(hour, sun, ObserveMoon(hour, sun, phase));
    }

    private void RefreshDaylight(bool cut, bool notify = true)
    {
        int previousMinute = StoryMinuteOfDay;
        var previousMode = DaylightMode;
        var previousLight = Daylight;
        double storyHour = _storyTimeline.ReadHour(Hour);
        StoryMinuteOfDay = MinuteAt(storyHour);
        DaylightMode = _storyTimeline.IsHeld ? DaylightMode.StoryHold
            : _preview.HasValue ? DaylightMode.DeveloperPreview : DaylightMode.FollowingStory;
        Daylight = _storyHoldLight ?? _preview ??
            SampleLight(storyHour, MoonMode == LunarCycleMode.Synodic ? StoryTime.LunarPhase : null);
        bool sunChanged = Daylight.SunDirection != previousLight.SunDirection;
        if (cut && (sunChanged || Daylight.Moon != previousLight.Moon)) DaylightRevision++;
        if (!notify) return;
        if (sunChanged) DaylightSunChanged?.Invoke(Daylight.SunDirection);
        if (DaylightMode != previousMode || (DaylightMode != DaylightMode.FollowingStory && previousLight.Hour != Daylight.Hour))
            DaylightModeChanged?.Invoke();
        if (StoryMinuteOfDay != previousMinute) StoryMinuteChanged?.Invoke(StoryMinuteOfDay);
    }
}
