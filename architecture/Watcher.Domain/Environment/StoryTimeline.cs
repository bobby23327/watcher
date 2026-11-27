using System;

namespace Watcher.Domain.Environment;

public readonly record struct IslandTime
{
    public const int HoursPerDay = 24;
    public double Hour { get; }
    public double LunarPhase { get; }

    public IslandTime(double hour, double lunarPhase)
    {
        if (!double.IsFinite(hour) || hour < 0 || hour >= HoursPerDay)
            throw new ArgumentOutOfRangeException(nameof(hour));
        if (!double.IsFinite(lunarPhase) || lunarPhase < 0 || lunarPhase >= Math.Tau)
            throw new ArgumentOutOfRangeException(nameof(lunarPhase));
        (Hour, LunarPhase) = (hour, lunarPhase);
    }

    internal IslandTime AdvanceFrom(IslandTime origin, IslandTime current) =>
        new(AdvanceHourFrom(origin.Hour, current.Hour),
            Wrap(LunarPhase + (current.LunarPhase - origin.LunarPhase), Math.Tau));

    internal double AdvanceHourFrom(double origin, double current) => Wrap(Hour + (current - origin), HoursPerDay);

    private static double Wrap(double value, double period)
    {
        if (value < 0) value += period;
        return value >= period ? value - period : value;
    }
}

public sealed class StoryTimeline
{
    private readonly record struct Anchor(IslandTime Simulation, IslandTime Story);
    private Anchor? _anchor;
    private StoryTimeHold? _hold;
    public bool IsHeld => _hold != null;

    public IslandTime Read(IslandTime simulation) => _hold?.Time ?? ReadRunning(simulation);

    public double ReadHour(double simulationHour)
    {
        if (!(simulationHour >= 0 && simulationHour < IslandTime.HoursPerDay))
            throw new ArgumentOutOfRangeException(nameof(simulationHour));
        if (_hold is { } hold) return hold.Time.Hour;
        return _anchor is { } anchor ? anchor.Story.AdvanceHourFrom(anchor.Simulation.Hour, simulationHour) : simulationHour;
    }

    public IslandTime ReadRunning(IslandTime simulation) => _anchor is { } anchor
        ? anchor.Story.AdvanceFrom(anchor.Simulation, simulation) : simulation;

    public StoryTimeHold BeginHold(IslandTime simulation, double hour, Func<IslandTime> readSimulation, Action changed)
    {
        ArgumentNullException.ThrowIfNull(readSimulation);
        ArgumentNullException.ThrowIfNull(changed);
        if (IsHeld) throw new InvalidOperationException("A story event already holds this station's time.");
        var time = new IslandTime(hour, ReadRunning(simulation).LunarPhase);
        _hold = new(time, this, readSimulation, changed);
        return _hold;
    }

    public void Restore(IslandTime simulation, IslandTime? story)
    {
        DiscardHold();
        _anchor = story is { } time && time != simulation ? new(simulation, time) : null;
    }

    public void DiscardHold()
    {
        _hold?.Revoke();
        _hold = null;
    }

    internal void EndHold(StoryTimeHold hold, StoryTimeHold.Ending ending, Func<IslandTime> readSimulation)
    {
        if (!ReferenceEquals(hold, _hold)) throw new InvalidOperationException("The story time hold is no longer current.");
        if (ending == StoryTimeHold.Ending.Completed)
        {
            var simulation = readSimulation();
            _anchor = hold.Time == simulation ? null : new(simulation, hold.Time);
        }
        DiscardHold();
    }
}

public sealed class StoryTimeHold : IDisposable
{
    internal enum Ending { Completed, Cancelled }

    private sealed record Binding(StoryTimeline Owner, Func<IslandTime> ReadSimulation, Action Changed);
    private Binding? _binding;
    public IslandTime Time { get; }
    public bool IsActive => _binding != null;

    internal StoryTimeHold(IslandTime time, StoryTimeline owner, Func<IslandTime> readSimulation, Action changed) =>
        (Time, _binding) = (time, new(owner, readSimulation, changed));

    public void Complete() => End(Ending.Completed);
    public void Cancel() => End(Ending.Cancelled);
    public void Dispose() => Cancel();

    private void End(Ending ending)
    {
        if (_binding is not { } binding) return;
        binding.Owner.EndHold(this, ending, binding.ReadSimulation);
        binding.Changed();
    }

    internal void Revoke() => _binding = null;
}
