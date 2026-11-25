using Godot;
using System;

public partial class Strandline : Skeleton3D, IEnvironmentPlayback
{
    private const int SampleGroups = 6;
    private ShoreBody[] _bodies;
    private IDriftSea _sea;
    private ShoreWaterSampler _samples;
    private int _group;
    private bool _sampleAll;
    private double _elapsed;
    private float _rate = 1;

    public float EnvironmentRate
    {
        set
        {
            if ((value == 0) != (_rate == 0) && _bodies != null)
            {
                foreach (var body in _bodies) body.PauseWater(value == 0);
                _sampleAll = value > 0;
            }
            _rate = value;
        }
    }

    public override void _Ready()
    {
        _bodies = new ShoreBody[GetBoneCount()];
        for (int i = 0; i < _bodies.Length; i++)
            _bodies[i] = GetNode<ShoreBody>(GetBoneName(i).ToString());
        if (_sea != null) _samples = new ShoreWaterSampler(_sea, _bodies.Length);
        SetPhysicsProcess(_sea != null);
    }

    public void BindOcean(IDriftSea sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        _sea = sea;
        if (_bodies != null) _samples = new ShoreWaterSampler(sea, _bodies.Length);
        SetPhysicsProcess(true);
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
        for (int i = _group; i < _bodies.Length; i += groups)
            _bodies[i].Observe(_sea, _elapsed, _samples, i);
        _group = (_group + 1) % groups;
        _sampleAll = false;
        for (int i = 0; i < _bodies.Length; i++)
        {
            var body = _bodies[i];
            body.ApplyWater();
            if (body.Freeze) continue;
            var pose = body.Transform;
            if (!GetBonePose(i).IsEqualApprox(pose)) SetBonePose(i, pose);
        }
    }
}
