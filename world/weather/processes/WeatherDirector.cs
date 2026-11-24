using System;
using System.Collections.Generic;

public enum WeatherControlMode { Automatic, Directed, PresetPreview }

// All mutable timing and random state belongs to this station. The scene resources can be shared.
public sealed class WeatherDirector
{
    private readonly List<WeatherProcess> _processes;
    private readonly Random _automatic;
    private readonly int _seed;
    internal void Suspend() => Mode = WeatherControlMode.PresetPreview;
    private int _lastAutomaticIndex = -1;

    public WeatherProcess CurrentProcess { get; private set; }
    public WeatherStage CurrentStage => CurrentProcess?.Stages[StageIndex]
        ?? throw new InvalidOperationException("Weather playback has not started.");
    public int StageIndex { get; private set; }
    public double StageElapsedSeconds { get; private set; }
    public int PlacementSeed { get; private set; }
    public WeatherControlMode Mode { get; private set; }
    public event Action StageChanged;

    public WeatherDirector(IReadOnlyList<WeatherProcess> processes, int seed)
    {
        ArgumentNullException.ThrowIfNull(processes);
        if (processes.Count == 0)
            throw new ArgumentException("The automatic weather list is empty.", nameof(processes));
        _processes = new List<WeatherProcess>(processes.Count);
        foreach (var process in processes)
        {
            ArgumentNullException.ThrowIfNull(process);
            process.Validate();
            if (_processes.Contains(process))
                throw new ArgumentException($"Duplicate automatic weather process: {process.DisplayName}.", nameof(processes));
            _processes.Add(process);
        }
        _seed = seed;
        _automatic = new Random(seed);
    }

    public void StartAutomatic()
    {
        if (CurrentProcess != null)
            throw new InvalidOperationException("Weather playback has already started.");
        SelectNextAutomatic();
    }

    public void Play(WeatherProcess process, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        process.Validate();
        Begin(process, WeatherControlMode.Directed, seed ?? _seed);
    }

    public void ResumeAutomatic()
    {
        if (CurrentProcess == null || Mode != WeatherControlMode.Automatic)
            SelectNextAutomatic();
    }

    public void SelectNextAutomatic()
    {
        int index = 0;
        if (_lastAutomaticIndex >= 0 && _processes.Count > 1)
        {
            index = _automatic.Next(_processes.Count - 1);
            if (index >= _lastAutomaticIndex) index++;
        }
        _lastAutomaticIndex = index;
        Begin(_processes[index], WeatherControlMode.Automatic, _automatic.Next());
    }

    private void Begin(WeatherProcess process, WeatherControlMode mode, int placementSeed)
    {
        CurrentProcess = process;
        Mode = mode;
        PlacementSeed = placementSeed;
        SetStage(0);
    }

    private void SetStage(int index)
    {
        StageIndex = index;
        StageElapsedSeconds = 0;
        StageChanged?.Invoke();
    }

    // The callback observes the time at the end of its slice, before a boundary changes the stage.
    public void Advance(double environmentSeconds, Action<double> advanceSlice)
    {
        ArgumentNullException.ThrowIfNull(advanceSlice);
        if (!double.IsFinite(environmentSeconds) || environmentSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(environmentSeconds));
        if (CurrentProcess == null)
            throw new InvalidOperationException("Weather playback has not started.");
        while (environmentSeconds > 0)
        {
            if (Mode == WeatherControlMode.PresetPreview)
            {
                advanceSlice(environmentSeconds);
                return;
            }
            double duration = CurrentStage.DurationSeconds;
            double remaining = duration - StageElapsedSeconds;
            double slice = Math.Min(environmentSeconds, remaining);
            StageElapsedSeconds = slice == remaining ? duration : StageElapsedSeconds + slice;
            advanceSlice(slice);
            environmentSeconds -= slice;
            if (Mode == WeatherControlMode.PresetPreview || StageElapsedSeconds < duration) continue;
            if (StageIndex + 1 < CurrentProcess.Stages.Count) SetStage(StageIndex + 1);
            else SelectNextAutomatic();
        }
    }
}
