using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Watcher.Domain.Weather;

public enum WeatherControlMode { Automatic, Directed, PresetPreview }

public sealed class WeatherDirector
{
    private readonly ConditionalWeakTable<WeatherProgramDefinition, CompiledWeatherProcess> _bindings = new();
    private readonly WeatherTimeline _timeline;
    private readonly WeatherProgramDefinition[] _automaticPrograms;
    private readonly Func<float> _formationSeconds;
    private readonly Func<WatchStation.SeaState, AirConditions> _defaultAir;
    internal event Action<CompiledWeatherStage> Preparing;
    public event Action StageChanged;
    internal ulong StageRevision { get; private set; }
    internal CompiledWeatherProcess Program => Binding(_timeline.Stage.Program);
    private CompiledWeatherProcess Binding(WeatherProgramDefinition schedule) =>
        schedule != null && _bindings.TryGetValue(schedule, out var program) ? program :
            throw new InvalidOperationException("No weather program is bound to this schedule.");
    internal CompiledWeatherStage Stage => Program.Stages[StageIndex];
    public WeatherProcess CurrentProcess => _timeline.Stage.Program == null ? null : Program.Source;
    public WeatherStage CurrentStage => Stage.Source;
    public int StageIndex => _timeline.Stage.Index;
    public double StageElapsedSeconds => _timeline.Elapsed;
    public int PlacementSeed => _timeline.Stage.Seed;
    public WeatherControlMode Mode => _timeline.Stage.Mode switch
    {
        PlaybackMode.Automatic => WeatherControlMode.Automatic,
        PlaybackMode.Directed => WeatherControlMode.Directed,
        PlaybackMode.Preview => WeatherControlMode.PresetPreview,
        _ => throw new InvalidOperationException("Unknown weather playback mode.")
    };

    public WeatherDirector(IReadOnlyList<WeatherProcess> processes, int seed)
        : this(processes, seed, () => Weather.DefaultCloudFormationSeconds) { }

    internal WeatherDirector(IReadOnlyList<WeatherProcess> processes, int seed, Func<float> formationSeconds,
        Func<WatchStation.SeaState, AirConditions> defaultAir = null, Func<int, int, int?> selectAutomatic = null)
    {
        ArgumentNullException.ThrowIfNull(processes);
        _formationSeconds = formationSeconds ?? throw new ArgumentNullException(nameof(formationSeconds));
        _defaultAir = defaultAir;
        if (processes.Distinct().Count() != processes.Count)
            throw new ArgumentException("Duplicate automatic weather process.", nameof(processes));
        _automaticPrograms = processes.Select(Compile).ToArray();
        _timeline = new WeatherTimeline(_automaticPrograms, seed, selectAutomatic);
        _timeline.Preparing += stage => Preparing?.Invoke(Binding(stage.Program).Stages[stage.Index]);
        _timeline.Changed += PublishStage;
    }

    private void PublishStage()
    {
        StageRevision++;
        StageChanged?.Invoke();
    }

    private WeatherProgramDefinition Compile(WeatherProcess source)
    {
        var program = new CompiledWeatherProcess(source, _formationSeconds(), _defaultAir);
        _bindings.Add(program.Schedule, program);
        return program.Schedule;
    }

    public void StartAutomatic()
    {
        if (CurrentProcess != null) throw new InvalidOperationException("Weather playback has already started.");
        SelectNextAutomatic();
    }

    public void Play(WeatherProcess process, int? seed = null) =>
        _timeline.Play(Compile(process), PlaybackMode.Directed, seed);

    internal void Preview(WeatherProcess process) => _timeline.Play(Compile(process), PlaybackMode.Preview);

    internal OffshoreWeatherResume CaptureFormalResume()
    {
        if (Mode == WeatherControlMode.PresetPreview || CurrentProcess is not { } process || process is WeatherPreview ||
            !OffshoreWeatherResume.IsProjectResource(process.ResourcePath))
            return null;
        var mode = Mode == WeatherControlMode.Automatic ? OffshoreWeatherMode.Automatic : OffshoreWeatherMode.Directed;
        return new(process.ResourcePath, StageIndex, StageElapsedSeconds, PlacementSeed, mode);
    }

    internal void RestoreFormalResume(OffshoreWeatherResume resume, Action<double> warmStage)
    {
        ArgumentNullException.ThrowIfNull(resume);
        resume.Validate();
        var process = resume.RequireProgram();
        var mode = resume.Mode == OffshoreWeatherMode.Automatic ? PlaybackMode.Automatic : PlaybackMode.Directed;
        var schedule = mode == PlaybackMode.Automatic
            ? _automaticPrograms.SingleOrDefault(program => Binding(program).Source.ResourcePath == resume.ProgramPath)
                ?? throw new InvalidDataException($"Saved automatic weather process '{resume.ProgramPath}' is outside the catalog.")
            : Compile(process);
        _timeline.Restore(new(schedule, resume.StageIndex, mode, resume.PlacementSeed), resume.StageElapsed, warmStage);
    }

    internal bool IsFormalSquallApproaching(double withinSeconds)
    {
        if (!double.IsFinite(withinSeconds) || withinSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(withinSeconds));
        if (Mode == WeatherControlMode.PresetPreview || CurrentProcess == null || CurrentProcess is WeatherPreview ||
            Stage.Sea == WatchStation.SeaState.Squall)
            return false;
        double remaining = Stage.Duration - StageElapsedSeconds;
        for (int index = StageIndex + 1; index < Program.Stages.Count && remaining <= withinSeconds; index++)
        {
            var stage = Program.Stages[index];
            if (stage.Sea == WatchStation.SeaState.Squall) return true;
            remaining += stage.Duration;
        }
        return false;
    }

    public void ResumeAutomatic()
    {
        if (CurrentProcess == null || Mode != WeatherControlMode.Automatic) SelectNextAutomatic();
    }

    public void SelectNextAutomatic() => _timeline.NextAutomatic();
    public void Advance(double seconds, Action<double> advanceSlice) => _timeline.Advance(seconds, advanceSlice);
}
