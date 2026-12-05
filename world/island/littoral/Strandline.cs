using Godot;
using System;

public partial class Strandline : Skeleton3D, IEnvironmentPlayback
{
    private const int SampleGroups = 6;
    private ShoreBody[] _bodies;
    private Transform3D[] _displayPoses;
    private IDriftSea _sea;
    private ShoreWaterSampler _samples;
    private int _group;
    private bool _sampleAll;
    private double _elapsed;
    private float _rate = 1;
    private bool _voyageDormant;
    private bool WaterPaused => _rate == 0f || _voyageDormant;

    public float EnvironmentRate
    {
        set
        {
            if (!float.IsFinite(value) || value < 0f) throw new ArgumentOutOfRangeException(nameof(value));
            bool wasPaused = WaterPaused;
            _rate = value;
            ApplyWaterPause(wasPaused, sampleOnResume: true);
        }
    }

    internal void SetVoyageDormant(bool dormant)
    {
        if (_voyageDormant == dormant) return;
        bool wasPaused = WaterPaused;
        _voyageDormant = dormant;
        ApplyWaterPause(wasPaused, sampleOnResume: false);
        SetPhysicsProcess(!dormant && _sea != null);
    }

    private void ApplyWaterPause(bool wasPaused, bool sampleOnResume)
    {
        bool paused = WaterPaused;
        if (paused == wasPaused || _bodies == null) return;
        foreach (var body in _bodies) body.PauseWater(paused);
        _sampleAll = !paused && sampleOnResume;
    }

    public override void _Ready()
    {
        _bodies = new ShoreBody[GetBoneCount()];
        _displayPoses = new Transform3D[_bodies.Length];
        for (int i = 0; i < _bodies.Length; i++)
        {
            _bodies[i] = GetNode<ShoreBody>(GetBoneName(i).ToString());
            _displayPoses[i] = GetBonePose(i);
        }
        if (_sea != null) _samples = new ShoreWaterSampler(_sea, _bodies.Length);
        SetPhysicsProcess(_sea != null && !_voyageDormant);
    }

    public void BindOcean(IDriftSea sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        _sea = sea;
        if (_bodies != null) _samples = new ShoreWaterSampler(sea, _bodies.Length);
        SetPhysicsProcess(!_voyageDormant);
    }

    public long[] GetShoreQueryTotals() =>
        (_samples ?? throw new InvalidOperationException("Bind the shoreline to its sea before reading query totals.")).Totals();

    public override void _PhysicsProcess(double delta)
    {
        if (_rate == 0) return;
        _elapsed += delta * _rate;
        _samples.BeginPhysicsStep();
        int groups = _sampleAll ? 1 : Mathf.Clamp(Mathf.FloorToInt(SampleGroups / _rate), 1, SampleGroups);
        _group %= groups;
        ObserveGroup(groups);
        _group = (_group + 1) % groups;
        _sampleAll = false;
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            body.ApplyWater();
            if (!body.TryReadDisplayPose(out var pose) || _displayPoses[i].IsEqualApprox(pose)) continue;
            SetBonePose(i, pose);
            // Skeleton3D decomposes the pose on write. Retain its comparison pose until the next write.
            _displayPoses[i] = GetBonePose(i);
        }
    }

    private void ObserveGroup(int groups)
    {
        int count = (_bodies.Length + groups - 1 - _group) / groups;
        if (!_samples.CanBatch(count))
        {
            for (int i = _group; i < _bodies.Length; i += groups)
                _bodies[i].Observe(_sea, _elapsed, _samples, i);
            return;
        }
        for (int i = _group; i < _bodies.Length; i += groups)
            if (_bodies[i].TryPrepareObservation(_elapsed, out var probe)) _samples.Queue(i, in probe);
        _samples.ResolveQueued();
        for (int i = 0; i < _samples.QueuedCount; i++)
        {
            var (body, observation) = _samples.GetResolved(i);
            _bodies[body].AcceptObservation(_elapsed, in observation);
        }
    }
}
