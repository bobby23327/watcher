using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Watcher.Domain.Weather;

public partial class Weather
{
    private const double FormalWarmupWindStepSeconds = 1d;
    private const int MaximumFormalWarmupWindSlices = 2048;
    private const float DefaultMammatusFrontTransitionSeconds = 30f;
    private const float DefaultMammatusPatchTransitionSeconds = 45f;
    [Export] public Godot.Collections.Array<WeatherProcess> Processes { get; set; } = new();
    [Export] public WeatherPreviewCatalog PreviewCatalog { get; set; }
    public Godot.Collections.Array<WeatherPreview> Previews => PreviewCatalog.Entries;
    private readonly Dictionary<WeatherPreset, WeatherPreview> _previews = new();
    [Export] public int WeatherSeed { get; set; } = 47149;
    public WeatherProcess CurrentProcess => HasProcess ? _director.CurrentProcess : null;
    public WeatherStage CurrentStage => HasProcess ? _director.CurrentStage : null;
    public WeatherControlMode ControlMode => _director.Mode;
    internal bool HasAirOverrides => _atmosphere.HasOverrides;
    internal string CurrentProgramLabel => ControlMode == WeatherControlMode.PresetPreview
        ? _previews[Preset].DisplayName
        : CurrentProcess == null ? "自动天气" : $"{CurrentProcess.DisplayName} · {CurrentStage.DisplayName}";
    public event Action ProgramChanged;
    private readonly WeatherInfluenceSet _influences = new();
    private readonly MammatusCoverage _coverage = new();
    private readonly MammatusPatch[] _patches = new MammatusPatch[MammatusCoverage.MaxPatches];
    private readonly List<WeatherInfluenceHandle> _stageEffects = new();
    private WeatherInfluence[] _preparedEffects = [];
    private CompiledWeatherStage _activeStage;
    private bool _installingStage;
    private bool _restoringFormalProgram;
    private WeatherDirector _director;
    private Action<double> _advanceSlice;
    private bool HasProcess => _director?.CurrentProcess != null && ControlMode != WeatherControlMode.PresetPreview;
    private AirConditions _stageAir;
    private CoverageTransition _stageCover, _localStageCover, _patchRadius;
    private float _patchCellVisibility;
    private Vector2 _patchCenterMeters;
    private bool _stageCellPending;
    internal bool HasWindInfluences => _influences.HasWind || NaturalWindVaries;
    internal bool HasSpatialAir => CellRain || CloudWallStrength > 0f || NaturalWindVaries || _influences.HasLocalAir;

    private void InitializeDirector()
    {
        ArgumentNullException.ThrowIfNull(PreviewCatalog);
        _advanceSlice = AdvanceSlice;
        foreach (var preview in Previews)
        {
            ArgumentNullException.ThrowIfNull(preview);
            preview.Validate();
            if (!Enum.IsDefined(preview.Preset) || !_previews.TryAdd(preview.Preset, preview))
                throw new ArgumentException($"Invalid or duplicate weather preview: {preview.Preset}.");
        }
        if (_previews.Count != Enum.GetValues<WeatherPreset>().Length)
            throw new ArgumentException("Every weather preset needs an authored preview.");
        var selectAutomatic = InitializeRegionalClimate();
        _director = new WeatherDirector(Processes, WeatherSeed, () => MammatusBuildSeconds, sea => Profile(sea).Read(),
            selectAutomatic);
        _director.Preparing += PrepareEffects;
        _director.StageChanged += OnStageChanged;
        _director.StartAutomatic();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        if (_director != null)
        {
            _director.Preparing -= PrepareEffects;
            _director.StageChanged -= OnStageChanged;
        }
        ReleaseStageEffects();
        _influences.Clear();
    }

    public void PlayProcess(WeatherProcess process, int? seed = null) => ChangeProgram(() => _director.Play(process, seed));

    public void ResumeAutomatic() => ChangeProgram(RestoreAutomatic);

    public OffshoreWeatherResume CaptureFormalResume() => _director.CaptureFormalResume();

    public void RestoreFormalResume(OffshoreWeatherResume resume) =>
        ChangeProgram(() => RestoreFormalProgram(resume));

    internal VoyageEnvironmentState CaptureVoyageWeatherAppearance(VoyageEnvironmentState environment) => environment with
    {
        CloudClockSeconds = _cloudClock,
        AuroraClockSeconds = Aurora.ClockSeconds,
        LastMajorStormEndedAt = double.IsFinite(_lastMajorEndedAt) ? _lastMajorEndedAt : null,
        ClimateShowers = CaptureClimateShowers(),
    };

    internal void RestoreVoyageWeatherAppearance(VoyageEnvironmentState environment)
    {
        if (environment.CloudClockSeconds is { } cloudClock)
        {
            _cloudClock = cloudClock;
            CloudShaderSource.Set(_air.Clouds, CloudClockUniform, (float)cloudClock);
            if (_coverage.Active) _air.UpdatePouches((float)cloudClock);
        }
        if (environment.AuroraClockSeconds is { } auroraClock) RestoreAuroraClock(auroraClock);
        _lastMajorEndedAt = environment.LastMajorStormEndedAt ?? double.NegativeInfinity;
        if (environment.ClimateShowers is { } climate) RestoreClimateShowers(climate);
    }

    public bool IsFormalSquallApproaching(double withinSeconds) => _director.IsFormalSquallApproaching(withinSeconds);

    private void RestoreAutomatic()
    {
        if (ControlMode == WeatherControlMode.Automatic && HasAirOverrides)
            _director.SelectNextAutomatic();
        else
            _director.ResumeAutomatic();
    }

    public WeatherInfluenceHandle AddInfluence(WeatherInfluence influence)
    {
        var handle = _influences.Add(influence);
        UpdateCoverage(0);
        if (_coverage.Active) _air.UpdatePouches((float)_cloudClock);
        RefreshAir();
        return handle;
    }

    private readonly Queue<Action> _programRequests = new();
    private bool _applyingProgram;

    // Gameplay may react to SeaChanged or ProgramChanged while a stage is being installed.
    private void ChangeProgram(Action request)
    {
        if (_applyingProgram) _programRequests.Enqueue(request);
        else RunTransaction(request, static (_, change) => change());
    }

    private void RunTransaction<T>(T argument, Action<Weather, T> apply)
    {
        if (_applyingProgram) throw new InvalidOperationException("A weather time step cannot re-enter its own transaction.");
        _applyingProgram = true;
        try
        {
            apply(this, argument);
            while (_programRequests.TryDequeue(out var next)) next();
        }
        finally
        {
            _programRequests.Clear();
            _applyingProgram = false;
        }
    }

    private void OnStageChanged()
    {
        if (_applyingProgram) EnterStage();
        else ChangeProgram(EnterStage);
    }

    private void PrepareEffects(CompiledWeatherStage stage)
    {
        var frame = GlobalTransform;
        var next = stage.Effects.Select(create => create(frame, stage.Duration)).ToArray();
        _influences.ValidateReplacement(next, _stageEffects, keepFadeOut: !_restoringFormalProgram);
        _preparedEffects = next;
    }

    private void EnterStage()
    {
        if (_restoringFormalProgram) ApplyStage(_director.Stage);
        else ApplyProgramChange(() => ApplyStage(_director.Stage));
    }

    private void ApplyProgramChange(Action apply)
    {
        var previousSea = CurrentWeather;
        var previousAir = Conditions;
        var previousTarget = TargetConditions;
        _installingStage = true;
        try
        {
            apply();
            AdvanceCloudWind(0);
            InvalidateCloudMaps();
            RefreshAir();
        }
        finally { _installingStage = false; }
        if (TargetConditions != previousTarget) TargetConditionsChanged?.Invoke(TargetConditions);
        if (Conditions != previousAir) ConditionsChanged?.Invoke(Conditions);
        if (CurrentWeather != previousSea) SeaChanged?.Invoke(CurrentWeather);
        PresetChanged?.Invoke(Preset);
        ProgramChanged?.Invoke();
    }

    private void RestoreFormalProgram(OffshoreWeatherResume resume)
    {
        _restoringFormalProgram = true;
        try { ApplyProgramChange(() => WarmFormalProgram(resume)); }
        finally { _restoringFormalProgram = false; }
    }

    private void WarmFormalProgram(OffshoreWeatherResume resume)
    {
        _director.RestoreFormalResume(resume, WarmFormalStage);
        QueueClimateShowerWarmup();
        var opening = _director.Stage.OpeningDischarge;
        _lightning.Reseed(resume.PlacementSeed, opening is { } cue && resume.StageElapsed < cue.Delay
            ? cue with { Delay = cue.Delay - (float)resume.StageElapsed } : null);
        PresentDischarges();
    }

    private void WarmFormalStage(double seconds)
    {
        double elapsed = Math.Min(seconds, _director.Stage.Duration);
        AdvanceTransitions(elapsed);
        AdvanceAirEnvelope(elapsed);
        AdvanceClimateBlend(seconds);
        foreach (var effect in _stageEffects)
            if (effect.IsActive && !effect.Advance(elapsed)) _influences.Remove(effect);
        var steering = _influences.SampleGlobal(new(_stageAir.Reading));
        double windStep = Math.Max(FormalWarmupWindStepSeconds, elapsed / MaximumFormalWarmupWindSlices);
        for (double offset = 0; offset < elapsed; offset += windStep)
        {
            float step = (float)Math.Min(windStep, elapsed - offset);
            _backgroundWind.Advance(steering, step);
            _cloudWind.Advance(steering, step);
        }
        UpdateCoverage((float)elapsed);
    }

    private void ResetFormalWeatherAppearance()
    {
        var fair = FairWeather.Read();
        _atmosphere.SetSnapshot(fair.Reading);
        _cloudWind = new CloudWind(fair);
        _backgroundWind = new CloudWind(fair);
        _cloudWind.Rebase(-_voyageOrigin * WeatherKilometresPerMetre);
        _backgroundWind.Rebase(-_voyageOrigin * WeatherKilometresPerMetre);
        _lightning = CreateDischarges();
        ResetDischargeCoordination();
        _stageCellPending = false;
        ResetStageCoverage();
        ApplyWeather(Vector2.Zero);
    }

    private void ApplyStage(CompiledWeatherStage stage)
    {
        ReleaseStageEffects();
        foreach (var influence in _preparedEffects) _stageEffects.Add(_influences.Add(influence));
        _preparedEffects = [];
        bool first = _director.StageIndex == 0;
        bool preview = ControlMode == WeatherControlMode.PresetPreview;
        if (first && _restoringFormalProgram) ResetFormalWeatherAppearance();
        bool initial = _activeStage == null;
        bool newCourse = first || _activeStage?.Cell != stage.Cell;
        _activeStage = stage;
        var cell = CellPreset(stage.Cell);
        _stageAir = stage.Air.Value;
        if (first)
        {
            if (preview) ResetDischargeCoordination();
            _lightning.Reseed(_director.PlacementSeed, stage.OpeningDischarge);
        }
        else if (newCourse || stage.OpeningDischarge.HasValue) _lightning.Reset(stage.OpeningDischarge);
        if (newCourse) ChangeStageCell();
        Preset = preview && _director.Program.PreviewPreset is WeatherPreset selected ? selected :
            stage.Cell != WeatherCellKind.None ? cell : stage.Sea.ToPreset();
        _atmosphere.Begin(stage.AirProgram, _stageAir.Reading, preview && !first);
        SetAirTarget(new(_atmosphere.Target));
        SetStageSwell(stage.Swell);
        SetSea(stage.Sea);
        BeginStageClimate(stage, first, initial);
        UpdateBaselineEscalation();
    }

    private void ReleaseStageEffects()
    {
        for (int i = _stageEffects.Count - 1; i >= 0; i--)
        {
            var effect = _stageEffects[i];
            if (_restoringFormalProgram && effect.IsActive) _influences.Remove(effect);
            else effect.Dispose();
        }
        _stageEffects.Clear();
    }

    private static WeatherPreset CellPreset(WeatherCellKind kind) => kind switch
    {
        WeatherCellKind.Supercell => WeatherPreset.Supercell,
        WeatherCellKind.Thundershower => WeatherPreset.Thundershower,
        WeatherCellKind.None => WeatherPreset.SeaBreeze,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private void ChangeStageCell()
    {
        // Keep the visible cell in the process slot until its footprint has dispersed.
        if (!_restoringFormalProgram && _cloudWind.CellVisibility > 0f)
        {
            _cloudWind.BeginDissipation();
            _stageCellPending = true;
        }
        else InstallStageCell(0d);
    }

    private void InstallStageCell(double remainingInSlice)
    {
        _stageCellPending = false;
        _localStageCover = _patchRadius = default;
        _patchCellVisibility = 0f;
        var cell = CellPreset(_activeStage.Cell);
        var process = _director.Program;
        double lifetime = cell == WeatherPreset.SeaBreeze ? 0d : StageCellLifetime(process, remainingInSlice);
        if (lifetime > 0d)
        {
            var origin = new Vector2(GlobalPosition.X, GlobalPosition.Z) * WeatherKilometresPerMetre;
            _cloudWind.SetCourse(cell, _stageAir, origin, process.SpawnDistanceKm, process.CrossTrackKm,
                _director.PlacementSeed, process.CourseWind, mature: false, lifetime: lifetime,
                preserveAxis: !_restoringFormalProgram);
        }
        else _cloudWind.ClearCell();
        PublishCloudWind();
    }

    private double StageCellLifetime(CompiledWeatherProcess process, double remainingInSlice)
    {
        var kind = _activeStage.Cell;
        double lifetime = remainingInSlice - _director.StageElapsedSeconds;
        for (int i = _director.StageIndex; i < process.Stages.Count && process.Stages[i].Cell == kind; i++)
        {
            if (i == process.Stages.Count - 1 && process.Schedule.Completion == ProgramCompletion.HoldFinalStage)
                return double.PositiveInfinity;
            lifetime += process.Stages[i].Duration;
        }
        return lifetime;
    }

    private void InvalidateCloudMaps()
    {
        _cloudShadows.Invalidate();
        _air.InvalidateCloudHistory();
        _skyReflection.Invalidate();
    }

    private void UpdateCoverage(float delta)
    {
        var stage = _activeStage;
        float global = stage?.Mammatus == MammatusScope.Global ? stage.MammatusStrength : 0;
        bool attached = !_stageCellPending && stage?.Mammatus == MammatusScope.Cell;
        float authoredSeconds = stage?.CoverageTransitionSeconds ?? 0f;
        float frontSeconds = authoredSeconds > 0f ? authoredSeconds : DefaultMammatusFrontTransitionSeconds;
        float patchSeconds = authoredSeconds > 0f ? authoredSeconds : DefaultMammatusPatchTransitionSeconds;
        float globalCover = _stageCover.Advance(global, delta, frontSeconds);
        if (attached) UpdateAttachedPatch(stage, delta, patchSeconds);
        if (_cloudWind.HasCell)
        {
            _patchCenterMeters = _cloudWind.CenterKm / WeatherKilometresPerMetre;
            _patchCellVisibility = _cloudWind.CellVisibility;
        }
        float localCover = _localStageCover.Advance(attached ? stage.MammatusStrength : 0f, delta, patchSeconds) * _patchCellVisibility;
        int count = _influences.GetMammatus(_patches, out float eventCover);
        if (localCover > 0)
            _patches[count++] = new MammatusPatch(_patchCenterMeters, _patchRadius.Value, localCover);
        bool changed = _coverage.Publish(_air.Clouds, Mathf.Max(eventCover, globalCover), _patches.AsSpan(0, count));
        if (changed && delta == 0) InvalidateCloudMaps();
    }

    private void UpdateAttachedPatch(CompiledWeatherStage stage, float delta, float seconds)
    {
        float radius = stage.MammatusRadiusKm * 1000f;
        if (_localStageCover.Value == 0f) _patchRadius = new(radius);
        _patchRadius.Advance(radius, delta, seconds);
    }

    private void ResetStageCoverage()
    {
        _stageCover = _localStageCover = _patchRadius = default;
        _patchCellVisibility = 0f;
    }

    private struct CoverageTransition(float value)
    {
        private float _from = value, _target = value, _elapsed, _duration;
        internal float Value { get; private set; } = value;

        internal float Advance(float target, float seconds, float duration)
        {
            if (target != _target)
            {
                _from = Value;
                _target = target;
                _elapsed = 0f;
                _duration = duration;
            }
            if (Value == target) return target;
            _elapsed = Mathf.Min(_duration, _elapsed + seconds);
            Value = _elapsed == _duration ? target : Mathf.Lerp(_from, target, Mathf.SmoothStep(0f, 1f, _elapsed / _duration));
            return Value;
        }
    }

    private void RefreshCell()
    {
        PublishCloudWind();
        InvalidateCloudMaps();
        RefreshAir();
    }
}
