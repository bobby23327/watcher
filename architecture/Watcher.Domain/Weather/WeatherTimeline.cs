using System;
using System.Collections.Generic;
using System.Linq;

namespace Watcher.Domain.Weather;

public enum PlaybackMode { Automatic, Directed, Preview }
public enum ProgramCompletion { ResumeAutomatic, HoldFinalStage }

public sealed class WeatherProgramDefinition
{
    private readonly double[] _durations;
    public int StageCount => _durations.Length;
    public ProgramCompletion Completion { get; }

    public WeatherProgramDefinition(IEnumerable<double> durations, ProgramCompletion completion = ProgramCompletion.ResumeAutomatic)
    {
        ArgumentNullException.ThrowIfNull(durations);
        if (!Enum.IsDefined(completion)) throw new ArgumentOutOfRangeException(nameof(completion));
        Completion = completion;
        _durations = durations.ToArray();
        if (_durations.Length == 0 || _durations.Any(d => !double.IsFinite(d) || d <= 0))
            throw new ArgumentException("A program requires at least one finite, positive stage duration.", nameof(durations));
    }

    public double DurationAt(int index) => _durations[index];
}

public readonly record struct WeatherStageStart(WeatherProgramDefinition Program, int Index, PlaybackMode Mode, int Seed);

public sealed class WeatherTimeline
{
    private readonly WeatherProgramDefinition[] _catalog;
    private readonly Random _automatic;
    private readonly Func<int, int, int?>? _selectAutomatic;
    private readonly int _seed;
    private int _lastAutomatic = -1;
    private int _revision;
    private (int Index, WeatherStageStart Stage)? _pendingAutomatic;
    private bool _preparing;
    public WeatherStageStart Stage { get; private set; }
    public double Elapsed { get; private set; }
    public event Action<WeatherStageStart>? Preparing;
    public event Action? Changed;

    public WeatherTimeline(IEnumerable<WeatherProgramDefinition> automatic, int seed,
        Func<int, int, int?>? selectAutomatic = null)
    {
        ArgumentNullException.ThrowIfNull(automatic);
        _catalog = automatic.ToArray();
        if (_catalog.Length == 0 || _catalog.Any(program => program is null) || _catalog.Distinct().Count() != _catalog.Length)
            throw new ArgumentException("The automatic catalog must contain distinct programs.", nameof(automatic));
        _seed = seed;
        _automatic = new Random(seed);
        _selectAutomatic = selectAutomatic;
    }

    public void Play(WeatherProgramDefinition program, PlaybackMode mode, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (mode is not (PlaybackMode.Directed or PlaybackMode.Preview)) throw new ArgumentOutOfRangeException(nameof(mode));
        Install(new WeatherStageStart(program, 0, mode, seed ?? _seed));
    }

    public void Restore(WeatherStageStart saved, double elapsed, Action<double> warmStage)
    {
        ArgumentNullException.ThrowIfNull(warmStage);
        int automaticIndex = ValidateRestore(saved, elapsed);
        var first = saved with { Index = 0 };
        Prepare(first);
        if (automaticIndex >= 0) _lastAutomatic = automaticIndex;
        _pendingAutomatic = null;
        Commit(first);
        for (int index = 0; index < saved.Index; index++)
            Advance(saved.Program.DurationAt(index), warmStage);
        Elapsed = elapsed;
        if (elapsed > 0) warmStage(elapsed);
    }

    private int ValidateRestore(WeatherStageStart stage, double elapsed)
    {
        ArgumentNullException.ThrowIfNull(stage.Program);
        if (stage.Mode is not (PlaybackMode.Automatic or PlaybackMode.Directed))
            throw new ArgumentOutOfRangeException(nameof(stage), "Only formal weather can be restored.");
        if (stage.Index < 0 || stage.Index >= stage.Program.StageCount)
            throw new ArgumentOutOfRangeException(nameof(stage));
        bool held = stage.Index + 1 == stage.Program.StageCount && stage.Program.Completion == ProgramCompletion.HoldFinalStage;
        if (!double.IsFinite(elapsed) || elapsed < 0 || (!held && elapsed > stage.Program.DurationAt(stage.Index)))
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (stage.Mode == PlaybackMode.Directed) return -1;
        int index = Array.IndexOf(_catalog, stage.Program);
        return index >= 0 ? index : throw new ArgumentException("The restored automatic program is not in the catalog.", nameof(stage));
    }

    public void NextAutomatic()
    {
        var pending = _pendingAutomatic ??= ChooseAutomatic();
        Prepare(pending.Stage);
        _lastAutomatic = pending.Index;
        _pendingAutomatic = null;
        Commit(pending.Stage);
    }

    private (int Index, WeatherStageStart Stage) ChooseAutomatic()
    {
        int index = 0;
        if (_catalog.Length > 1 && _lastAutomatic >= 0)
        {
            int? chosen = _selectAutomatic?.Invoke(_lastAutomatic, _catalog.Length);
            if (chosen is int preferred)
            {
                if (preferred < 0 || preferred >= _catalog.Length)
                    throw new ArgumentOutOfRangeException(nameof(preferred), "Automatic program selector returned an invalid index.");
                index = preferred;
            }
            else
            {
                index = _automatic.Next(_catalog.Length - 1);
                if (index >= _lastAutomatic) index++;
            }
        }
        return (index, new WeatherStageStart(_catalog[index], 0, PlaybackMode.Automatic, _automatic.Next()));
    }

    public void Advance(double seconds, Action<double> advanceSlice)
    {
        ArgumentNullException.ThrowIfNull(advanceSlice);
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (Stage.Program is null) throw new InvalidOperationException("Weather playback has not started.");
        while (seconds > 0)
        {
            var stage = Stage;
            int revision = _revision;
            bool final = stage.Index + 1 == stage.Program.StageCount;
            double remaining = final && stage.Program.Completion == ProgramCompletion.HoldFinalStage ? double.PositiveInfinity :
                stage.Program.DurationAt(stage.Index) - Elapsed;
            double slice = Math.Min(remaining, seconds);
            Elapsed = slice == remaining ? stage.Program.DurationAt(stage.Index) : Elapsed + slice;
            if (slice > 0) advanceSlice(slice);
            seconds -= slice;
            if (revision != _revision || slice < remaining) continue;
            if (final) NextAutomatic();
            else Install(stage with { Index = stage.Index + 1 });
        }
    }

    private void Install(WeatherStageStart next)
    {
        Prepare(next);
        Commit(next);
    }

    private void Prepare(WeatherStageStart next)
    {
        if (_preparing) throw new InvalidOperationException("Cannot change playback while validating an incoming weather stage.");
        _preparing = true;
        try { Preparing?.Invoke(next); }
        finally { _preparing = false; }
    }

    private void Commit(WeatherStageStart next)
    {
        Stage = next;
        Elapsed = 0;
        _revision++;
        Changed?.Invoke();
    }
}
