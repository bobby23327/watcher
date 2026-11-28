using Godot;
using System;

[Tool]
public partial class WaveParticles : Node
{
    public const int NoTask = -1;
    private const int MaxStepsPerSnapshot = 20;
    public const float FairGain = 0.56f;
    public const float StormGain = 1.52f;
    private static class Uniform
    {
        internal static readonly StringName CoastalBed = "coastal_bed";
        internal static readonly StringName CoastalGrid = "coastal_grid";
        internal static readonly StringName ShoreDistance = "shore_distance";
        internal static readonly StringName WaveField = "particle_wave_field";
        internal static readonly StringName WaveTimes = "particle_wave_times";
        internal static readonly StringName WaveGain = "particle_wave_gain";
    }

    private float _strength = 1.0f;
    [Export]
    public float Strength
    {
        get => _strength;
        set
        {
            if (!(float.IsFinite(value) && value >= 0.0f))
                throw new InvalidOperationException("Wave particle strength must be finite and nonnegative.");
            _strength = value;
        }
    }
    public CoastalBathymetry Bed => _solver.Bed ?? throw new InvalidOperationException("Set up coastal particles before reading bathymetry.");
    internal bool CanDisplaceSurface => _gain > 0;
    private readonly WaveParticlesSolver _solver = new();
    internal ulong ShoreSamplingVersion { get; private set; }
    private WaveBarrierSegments _barriers = WaveBarrierSegments.Empty;
    private long _task = NoTask;
    private bool _discardPending = false;
    private WaveParticlesSolver.Population _nextPopulation = WaveParticlesSolver.Population.Continue;
    private bool _settled = false;
    private float _elapsed = 0.0f;
    private float _visibleStep = WaveParticlesSolver.StepSeconds;
    private float _queuedStep = WaveParticlesSolver.StepSeconds;
    private float _lastClock = 0.0f;
    private float _fraction = 0.0f;
    private float _gain = 0.0f;
    private Vector2 _initialHeading;
    private Vector2? _airVelocity;
    private float _offshoreRiseMeters;
    private Vector2 _times = new Vector2(0.0f, WaveParticlesSolver.StepSeconds);

    internal void Setup(Vector2 windDirection, CoastalBathymetry bed, float offshoreRiseMeters)
    {
        ShoreSamplingVersion++;
        JoinTask();
        SetOffshoreRise(offshoreRiseMeters);
        _solver.Start(windDirection, bed, offshoreRiseMeters);
        _initialHeading = windDirection.Normalized();
        _airVelocity = null;
        _solver.Field.Upload();
        _elapsed = 0.0f;
        _visibleStep = _queuedStep = WaveParticlesSolver.StepSeconds;
        _lastClock = 0.0f;
        _fraction = 0.0f;
        _settled = false;
        _discardPending = false;
        _nextPopulation = WaveParticlesSolver.Population.Continue;
        _times = new Vector2(0.0f, WaveParticlesSolver.StepSeconds);
        _gain = Strength * FairGain;
    }

    public override void _ExitTree()
    {
        JoinTask();
    }

    internal void SetAirVelocity(Vector2 velocity) => _airVelocity = velocity;

    internal void SetBarrierWaterline(WaveBarrierSegments barriers) =>
        _barriers = barriers ?? throw new ArgumentNullException(nameof(barriers));

    public void SetOffshoreRise(float meters)
    {
        if (!float.IsFinite(meters) || meters < 0)
            throw new ArgumentOutOfRangeException(nameof(meters));
        _offshoreRiseMeters = meters;
    }

    public void UpdateField(float clock, Vector2 weather, float tideLevel = 0f)
    {
        if (!float.IsFinite(tideLevel)) throw new ArgumentOutOfRangeException(nameof(tideLevel));
        if (!(clock >= _lastClock && float.IsFinite(clock)))
            throw new InvalidOperationException("Wave particle time must advance monotonically.");
        ShoreSamplingVersion++;
        var delta = clock - _lastClock;
        _lastClock = clock;
        if (weather.Y >= 1.0f)
        {
            Settle();
            return;
        }
        if (Strength <= 0.0f)
        {
            _gain = 0.0f;
            return;
        }
        _settled = false;
        float seaGain = _airVelocity.HasValue ? FairGain : Mathf.Lerp(FairGain, StormGain, weather.X);
        _gain = Strength * seaGain * (1.0f - weather.Y);
        if (delta == 0) return;
        // Keep only a bounded gap if rendering stalls while a worker owns the next field.
        _elapsed = Mathf.Min(_elapsed + delta, _visibleStep + MaxStepsPerSnapshot * WaveParticlesSolver.StepSeconds);
        PresentReadySnapshot();
        if (_task == NoTask)
            QueueNext(weather, Mathf.Max(delta, _elapsed - _visibleStep), tideLevel);
        _fraction = Mathf.Min(1.0f, _elapsed / _visibleStep);
        _times = new Vector2(clock - _elapsed, clock - _elapsed + _visibleStep);
    }

    private void PresentReadySnapshot()
    {
        if (_task == NoTask || !WorkerThreadPool.IsTaskCompleted(_task))
            return;
        if (_discardPending)
        {
            JoinTask();
            _discardPending = false;
        }
        else if (_elapsed >= _visibleStep)
        {
            JoinTask();
            _solver.Field.PublishSnapshot();
            _solver.Field.Upload();
            _elapsed -= _visibleStep;
            _visibleStep = _queuedStep;
        }
    }

    private void QueueNext(Vector2 weather, float seconds, float tideLevel)
    {
        // The worker owns the ray state and the third grid. Sampling and GPU uploads use only the two published grids.
        var population = _nextPopulation;
        var heading = _initialHeading;
        float windGain = 1;
        if (_airVelocity is Vector2 wind)
        {
            float speed = wind.Length();
            heading = speed > 0 ? wind / speed : _initialHeading;
            weather.X = Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, speed);
            windGain = Mathf.Min(speed / AirConditions.FairSpeed, 1) * Mathf.Lerp(1, StormGain / FairGain, weather.X);
        }
        // Integrate the skipped wave ticks in one worker and upload only the final snapshot.
        int steps = Mathf.Clamp(Mathf.CeilToInt(seconds / WaveParticlesSolver.StepSeconds), 1, MaxStepsPerSnapshot);
        _queuedStep = steps * WaveParticlesSolver.StepSeconds;
        float rise = _offshoreRiseMeters;
        var barriers = _barriers;
        var advance = Callable.From(() => _solver.PrepareSteps(weather, population, heading, windGain, steps, rise, barriers, tideLevel));
        _task = WorkerThreadPool.AddTask(advance, false, "Coastal wave particles");
        _nextPopulation = WaveParticlesSolver.Population.Continue;
    }

    internal void SeekVoyageClock(float clock)
    {
        Settle();
        _lastClock = clock;
        _times = new Vector2(clock, clock + WaveParticlesSolver.StepSeconds);
    }

    private void Settle()
    {
        if (!_settled)
        {
            _solver.Field.ClearVisible();
            _solver.Field.Upload();
            _discardPending = _task != NoTask;
            _nextPopulation = WaveParticlesSolver.Population.ReformAfterCalm;
            _settled = true;
        }
        if (_discardPending)
        {
            PresentReadySnapshot();
        }
        _elapsed = 0.0f;
        _visibleStep = WaveParticlesSolver.StepSeconds;
        _fraction = 0.0f;
        _gain = 0.0f;
    }

    private void JoinTask()
    {
        if (_task != NoTask)
        {
            var result = WorkerThreadPool.WaitForTaskCompletion(_task);
            if (result != Error.Ok)
                throw new InvalidOperationException("Could not join the particle wave field task.");
            _task = NoTask;
        }
    }

    public void BindTo(ShaderMaterial material)
    {
        if (material.GetShaderParameter(Uniform.CoastalBed).AsGodotObject() != _solver.Bed.Texture)
        {
            material.SetShaderParameter(Uniform.CoastalBed, Bed.Texture);
            material.SetShaderParameter(Uniform.CoastalGrid, Bed.GridMapping);
            material.SetShaderParameter(Uniform.ShoreDistance, Bed.ShoreDistance);
        }
        material.SetShaderParameter(Uniform.WaveField, _solver.Field.Texture);
        material.SetShaderParameter(Uniform.WaveTimes, _times);
        material.SetShaderParameter(Uniform.WaveGain, _gain);
    }

    public float HeightAt(Vector2 coastXz)
    {
        return _gain * _solver.Field.HeightAt(coastXz, _fraction);
    }

    internal int DrawBreakers(MultiMesh ribbons, CrestFrontField foam, Vector2 eye, float coverage) =>
        _solver.Field.DrawBreakers(ribbons, foam, eye, _fraction, coverage * _gain / FairGain);
}
