using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class Weather
{
    [Export] public Godot.Collections.Array<WeatherProcess> Processes { get; set; } = new();
    [Export] public WeatherPreviewCatalog PreviewCatalog { get; set; }
    public Godot.Collections.Array<WeatherPreview> Previews => PreviewCatalog.Entries;
    private readonly Dictionary<WeatherPreset, WeatherPreview> _previews = new();
    [Export] public int WeatherSeed { get; set; } = 47149;
    public WeatherProcess CurrentProcess => HasProcess ? _director.CurrentProcess : null;
    public WeatherStage CurrentStage => HasProcess ? _director.CurrentStage : null;
    public WeatherControlMode ControlMode => _director.Mode;
    internal bool HasAirOverrides => _atmosphere.HasOverrides;
    public event Action ProgramChanged;
    private readonly WeatherInfluenceSet _influences = new();
    private readonly MammatusCoverage _coverage = new();
    private readonly MammatusPatch[] _patches = new MammatusPatch[MammatusCoverage.MaxPatches];
    private readonly List<WeatherInfluenceHandle> _stageEffects = new();
    private WeatherInfluence[] _preparedEffects = [];
    private CompiledWeatherStage _activeStage;
    private bool _installingStage;
    private WeatherDirector _director;
    private Action<double> _advanceSlice;
    private bool HasProcess => _director?.CurrentProcess != null && ControlMode != WeatherControlMode.PresetPreview;
    private AirConditions _stageAir;
    private CoverageTransition _stageCover, _localStageCover;
    private float _patchRadiusMeters;
    private Vector2 _patchCenterMeters;
    internal bool HasWindInfluences => _influences.HasWind;
    internal bool HasSpatialAir => CellRain || _influences.HasLocalAir;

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
        _director = new WeatherDirector(Processes, WeatherSeed, () => MammatusBuildSeconds, sea => Profile(sea).Read());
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
        _influences.ValidateReplacement(next, _stageEffects);
        _preparedEffects = next;
    }

    private void EnterStage()
    {
        var previousSea = CurrentWeather;
        var previousAir = Conditions;
        var previousTarget = TargetConditions;
        _installingStage = true;
        try
        {
            ApplyStage(_director.Stage);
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

    private void ApplyStage(CompiledWeatherStage stage)
    {
        ReleaseStageEffects();
        foreach (var influence in _preparedEffects) _stageEffects.Add(_influences.Add(influence));
        _preparedEffects = [];
        bool first = _director.StageIndex == 0;
        bool preview = ControlMode == WeatherControlMode.PresetPreview;
        if (preview && first) _stageCover = _localStageCover = default;
        _activeStage = stage;
        var cell = CellPreset(stage.Cell);
        _stageAir = stage.Air.Value;
        if (first || _cloudWind.Preset != cell) StartStageCell(cell, _stageAir, first);
        else if (stage.OpeningDischarge.HasValue && _eventCell == null) _lightning.Reset(stage.OpeningDischarge);
        Preset = preview && _director.Program.PreviewPreset is WeatherPreset selected ? selected :
            stage.Cell != WeatherCellKind.None ? cell : stage.Sea.ToPreset();
        _atmosphere.Begin(stage.AirProgram, _stageAir.Reading, preview && !first);
        SetAirTarget(new(_atmosphere.Target));
        SetSea(stage.Sea);
    }

    private void ReleaseStageEffects()
    {
        for (int i = _stageEffects.Count - 1; i >= 0; i--) _stageEffects[i].Dispose();
        _stageEffects.Clear();
    }

    private static WeatherPreset CellPreset(WeatherCellKind kind) => kind switch
    {
        WeatherCellKind.Supercell => WeatherPreset.Supercell,
        WeatherCellKind.Thundershower => WeatherPreset.Thundershower,
        WeatherCellKind.None => WeatherPreset.SeaBreeze,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private void StartStageCell(WeatherPreset cell, AirConditions target, bool newProcess)
    {
        if (_eventCell == null)
        {
            CaptureClearingCell();
            if (newProcess) _lightning.Reseed(_director.PlacementSeed, _activeStage.OpeningDischarge);
            else _lightning.Reset(_activeStage.OpeningDischarge);
        }
        var process = _director.Program;
        var origin = new Vector2(GlobalPosition.X, GlobalPosition.Z) * 0.001f;
        _cloudWind.SetCourse(cell, target, origin, process.SpawnDistanceKm, process.CrossTrackKm, _director.PlacementSeed, process.CourseWind);
    }

    private void CaptureClearingCell()
    {
        if (_clearingCell.Z == 0 && _lightning.IsLightingCloud &&
            ActiveCell.Preset is WeatherPreset.Supercell or WeatherPreset.Thundershower)
            _clearingCell = _air.Clouds.GetShaderParameter("storm_cell").AsVector4();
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
        float fadeSeconds = stage is { CoverageTransitionSeconds: > 0 } ? stage.CoverageTransitionSeconds : TransitionSeconds;
        float global = stage?.Mammatus == MammatusScope.Global ? stage.MammatusStrength : 0;
        bool attached = stage?.Mammatus == MammatusScope.Cell && _eventCell == null;
        float globalCover = _stageCover.Advance(global, delta, fadeSeconds);
        float localCover = _localStageCover.Advance(attached ? stage.MammatusStrength : 0, delta, fadeSeconds);
        if (attached)
        {
            _patchCenterMeters = _cloudWind.CenterKm * 1000f;
            _patchRadiusMeters = stage.MammatusRadiusKm * 1000f;
        }
        int count = _influences.GetMammatus(_patches, out float eventCover);
        if (localCover > 0)
            _patches[count++] = new MammatusPatch(_patchCenterMeters, _patchRadiusMeters, localCover);
        bool changed = _coverage.Publish(_air.Clouds, Mathf.Max(eventCover, globalCover), _patches.AsSpan(0, count));
        if (changed && delta == 0) InvalidateCloudMaps();
    }

    private struct CoverageTransition
    {
        private float _from, _target, _value, _elapsed;

        internal float Advance(float target, float seconds, float duration)
        {
            if (target != _target)
            {
                _from = _value;
                _target = target;
                _elapsed = 0;
            }
            if (_value == target) return target;
            _elapsed = Mathf.Min(duration, _elapsed + seconds);
            _value = Mathf.Lerp(_from, target, _elapsed / duration);
            return _value;
        }
    }

    private CloudWind _eventCell;
    private double _eventSeconds;

    // The sky has one convective cell channel. Gameplay temporarily takes it over while the process keeps time.
    public IDisposable SpawnStormCell(WeatherCellKind kind, Vector2 centerMeters, double durationSeconds, int seed)
    {
        if (!Enum.IsDefined(kind) || kind == WeatherCellKind.None) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!centerMeters.IsFinite()) throw new ArgumentOutOfRangeException(nameof(centerMeters));
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        if (_eventCell != null) throw new InvalidOperationException("A gameplay storm cell already occupies the convective channel.");
        CaptureClearingCell();
        var cell = new CloudWind(BackgroundAir);
        cell.SetCourse(CellPreset(kind), RegionalAir, centerMeters * 0.001f, 0, 0, seed);
        _eventCell = cell;
        _eventSeconds = durationSeconds;
        _lightning.Reseed(seed);
        RefreshCell();
        return new StormCellLease(this, cell);
    }

    private sealed class StormCellLease(Weather owner, CloudWind cell) : IDisposable
    {
        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(owner)) owner.ReleaseEventCell(cell);
        }
    }

    private void ReleaseEventCell(CloudWind cell)
    {
        if (_eventCell != cell) return;
        if (IsInsideTree()) CaptureClearingCell();
        _eventCell = null;
        _lightning.Reset();
        if (IsInsideTree()) RefreshCell();
    }

    private void RefreshCell()
    {
        PublishCloudWind();
        InvalidateCloudMaps();
        RefreshAir();
    }
}
