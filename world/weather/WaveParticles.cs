using Godot;
using System;

[Tool]
public partial class WaveParticles : Node
{
    public const int NoTask = -1;
    public const float FairGain = 0.56f;
    public const float StormGain = 1.52f;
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
    private readonly WaveParticlesSolver _solver = new();
    private long _task = NoTask;
    private bool _discardPending = false;
    private WaveParticlesSolver.Population _nextPopulation = WaveParticlesSolver.Population.Continue;
    private bool _settled = false;
    private float _elapsed = 0.0f;
    private float _lastClock = 0.0f;
    private float _fraction = 0.0f;
    private float _gain = 0.0f;
    private Vector2 _times = new Vector2(0.0f, WaveParticlesSolver.StepSeconds);

    public void Setup(Vector2 windDirection)
    {
        JoinTask();
        _solver.Start(windDirection);
        _solver.Field.Upload();
        _elapsed = 0.0f;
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

    public void UpdateField(float clock, Vector2 weather)
    {
        if (!(clock >= _lastClock && float.IsFinite(clock)))
            throw new InvalidOperationException("Wave particle time must advance monotonically.");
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
        _gain = Strength * Mathf.Lerp(FairGain, StormGain, weather.X) * (1.0f - weather.Y);
        _elapsed = Mathf.Min(_elapsed + Mathf.Min(delta, WaveParticlesSolver.StepSeconds), 2.0f * WaveParticlesSolver.StepSeconds);
        PresentReadySnapshot();
        if (_task == NoTask)
        {
            QueueNext(weather);
        }
        _fraction = Mathf.Min(1.0f, _elapsed / WaveParticlesSolver.StepSeconds);
        _times = new Vector2(clock - _elapsed, clock - _elapsed + WaveParticlesSolver.StepSeconds);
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
        else if (_elapsed >= WaveParticlesSolver.StepSeconds)
        {
            JoinTask();
            _solver.Field.PublishSnapshot();
            _solver.Field.Upload();
            _elapsed -= WaveParticlesSolver.StepSeconds;
        }
    }

    private void QueueNext(Vector2 weather)
    {
        // The worker owns the ray state and the third grid. Sampling and GPU uploads use only the two published grids.
        var population = _nextPopulation;
        _task = WorkerThreadPool.AddTask(Callable.From(() => _solver.PrepareStep(weather, population)), false, "Coastal wave particles");
        _nextPopulation = WaveParticlesSolver.Population.Continue;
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
        if (material.GetShaderParameter("coastal_bed").AsGodotObject() != _solver.Bed.Texture)
            material.SetShaderParameter("coastal_bed", _solver.Bed.Texture);
        material.SetShaderParameter("particle_wave_field", _solver.Field.Texture);
        material.SetShaderParameter("particle_wave_times", _times);
        material.SetShaderParameter("particle_wave_gain", _gain);
    }

    public float HeightAt(Vector2 worldXz)
    {
        return _gain * _solver.Field.HeightAt(worldXz, _fraction);
    }
}
