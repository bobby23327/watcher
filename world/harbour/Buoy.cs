using Godot;
using System;

public partial class Buoy : Node3D, IEnvironmentPlayback
{
    public float EnvironmentRate { private get; set; } = 1;
    [Export(PropertyHint.Range, "0.1,12.0,0.1")]
    public float FlashPeriodSeconds { get; set; } = 2.6f;

    [Export(PropertyHint.Range, "0.02,1.0,0.01")]
    public float FlashDuty { get; set; } = 0.2f;

    [Export(PropertyHint.Range, "0.1,2.0,0.05")]
    public float HullSampleRadius { get; set; } = 0.9f;

    private AnimatableBody3D _hull;
    private Node3D _halo;
    private StandardMaterial3D _signalGlass;
    private Func<Vector2, float> _sampleHeight;
    private float _elapsed;

    public override void _Ready()
    {
        if (!float.IsFinite(HullSampleRadius) || HullSampleRadius <= 0.0f)
            throw new ArgumentOutOfRangeException(nameof(HullSampleRadius));
        if (!float.IsFinite(FlashPeriodSeconds) || FlashPeriodSeconds <= 0.0f)
            throw new ArgumentOutOfRangeException(nameof(FlashPeriodSeconds));
        if (!float.IsFinite(FlashDuty) || FlashDuty <= 0.0f || FlashDuty > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(FlashDuty));
        _hull = GetNode<AnimatableBody3D>("FloatingHull");
        var beacon = _hull.GetNode<Node3D>("FlashingBeacon");
        _halo = beacon.GetNode<MeshInstance3D>("SeaMistHalo");
        _signalGlass = (StandardMaterial3D)beacon.GetNode<MeshInstance3D>("FresnelLens").MaterialOverride;
        if (_sampleHeight != null)
            FollowWave();
    }

    public void BindHeightSampler(Func<Vector2, float> sampler)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        _sampleHeight = sampler;
        if (IsNodeReady())
            FollowWave();
    }

    public override void _Process(double deltaSeconds)
    {
        _elapsed = (_elapsed + (float)deltaSeconds * EnvironmentRate) % FlashPeriodSeconds;
        bool lit = _elapsed < FlashPeriodSeconds * FlashDuty;
        if (_halo.Visible != lit)
        {
            _halo.Visible = lit;
            _signalGlass.EmissionEnabled = lit;
        }
        // The FFT advances on render frames. The plating and its physics body share that sample.
        if (_sampleHeight != null)
            FollowWave();
    }

    private void FollowWave()
    {
        var point = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        float height = _sampleHeight(point);
        float dx = (_sampleHeight(point + Vector2.Right * HullSampleRadius) - height) / HullSampleRadius;
        float dz = (_sampleHeight(point + Vector2.Down * HullSampleRadius) - height) / HullSampleRadius;
        var up = new Vector3(-dx, 1.0f, -dz).Normalized();
        var forward = GlobalBasis.Z;
        var right = up.Cross(forward).Normalized();
        var attitude = new Basis(right, up, right.Cross(up).Normalized());
        _hull.GlobalTransform = new Transform3D(attitude, new Vector3(point.X, height, point.Y));
    }
}
