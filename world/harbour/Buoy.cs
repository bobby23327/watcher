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
        _hull.GlobalTransform = WaterplanePose(point, HullSampleRadius, GlobalBasis.Z, _sampleHeight);
    }

    internal static Transform3D WaterplanePose(Vector2 point, float radius, Vector3 reverseHeading,
        Func<Vector2, float> sampleHeight)
    {
        // Four equal columns at R / sqrt(2) integrate the circular waterplane's area and second moments.
        float arm = radius * Mathf.Sqrt(0.5f);
        float east = sampleHeight(point + Vector2.Right * arm);
        float west = sampleHeight(point - Vector2.Right * arm);
        float south = sampleHeight(point + Vector2.Down * arm);
        float north = sampleHeight(point - Vector2.Down * arm);
        float height = (east + west + south + north) * 0.25f;
        if (!float.IsFinite(height)) throw new InvalidOperationException("Buoy flotation needs finite water-column heights.");
        float dx = (east - west) / (2f * arm);
        float dz = (south - north) / (2f * arm);
        var up = new Vector3(-dx, 1.0f, -dz).Normalized();
        var right = up.Cross(reverseHeading).Normalized();
        var attitude = new Basis(right, up, right.Cross(up).Normalized());
        return new Transform3D(attitude, new Vector3(point.X, height, point.Y));
    }
}
