using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class LayeredRain : GpuParticles3D, IEnvironmentPlayback
{
    private const float MidBirthHeight = 16f;
    private const float NearBirthHeight = 5f;
    private const float NearFallSpeed = 15f;
    private const float CameraCutMeters = 24f;
    private const float BandTransport = 0.36f;
    private const float LightRainRate = 6f;
    private const float DenseRainRate = 40f;
    private GpuParticles3D _near;
    private FogVolume _curtain;
    private ShaderMaterial _midStreaks, _nearStreaks, _bands;
    private Vector2 _wind, _bandDrift;
    private double _bandSeconds;
    private Vector3? _lastEye;
    private float _dropRate = -1f;
    private float? _uniformRate;
    private IReadOnlyList<TowerShelter> _shelters = Array.Empty<TowerShelter>();
    private readonly Vector4[] _cylinders = new Vector4[ExposureField.MaxShelters];
    private readonly float[] _heights = new float[ExposureField.MaxShelters];
    private int _publishedCount = -1;
    public float EnvironmentRate { set => SpeedScale = _near.SpeedScale = value; }

    public override void _Ready()
    {
        _near = GetNode<GpuParticles3D>("NearDrops");
        _curtain = GetNode<FogVolume>("DistantCurtain");
        _midStreaks = DrawMaterial(this);
        _nearStreaks = DrawMaterial(_near);
        _bands = (ShaderMaterial)_curtain.Material;
    }

    private static ShaderMaterial DrawMaterial(GpuParticles3D pool) =>
        (ShaderMaterial)((PrimitiveMesh)pool.DrawPass1).Material;

    public void SetWind(Vector2 wind)
    {
        if (!wind.IsFinite()) throw new ArgumentOutOfRangeException(nameof(wind));
        _wind = wind;
        SetFall(this, Weather.RainFallSpeed);
        SetFall(_near, NearFallSpeed);
        _midStreaks.SetShaderParameter("rain_slope", wind / Weather.RainFallSpeed);
        _bands.SetShaderParameter("rain_slope", wind / Weather.RainFallSpeed);
    }

    private void SetFall(GpuParticles3D pool, float fallSpeed)
    {
        var fall = new Vector3(_wind.X, -fallSpeed, _wind.Y);
        var motion = (ParticleProcessMaterial)pool.ProcessMaterial;
        motion.Direction = fall.Normalized();
        motion.InitialVelocityMin = fall.Length() * 0.94f;
        motion.InitialVelocityMax = fall.Length() * 1.06f;
    }

    public void SetRainRate(float rate)
    {
        if (_uniformRate == rate) return;
        SetDropRate(rate);
        _uniformRate = rate;
        Visible = _curtain.Visible = rate > 0;
        _bands.SetShaderParameter("downpour", rate * 0.01f);
        _bands.SetShaderParameter("shower_base_m", 0f);
        _bands.SetShaderParameter("rain_slope", _wind / Weather.RainFallSpeed);
    }

    private void SetDropRate(float rate)
    {
        if (!float.IsFinite(rate) || rate < 0 || rate > 100)
            throw new ArgumentOutOfRangeException(nameof(rate));
        if (rate == _dropRate) return;
        _dropRate = rate;
        float fraction = rate * 0.01f;
        float downpour = Mathf.SmoothStep(LightRainRate, DenseRainRate, rate);
        float density = Mathf.Lerp(0.38f, 1f, downpour);
        AmountRatio = Mathf.Sqrt(fraction) * density;
        _near.AmountRatio = Mathf.Pow(fraction, 0.72f) * density;
        Emitting = _near.Emitting = rate > 0;
        float contrast = Mathf.SmoothStep(0, 2.5f, rate);
        _midStreaks.SetShaderParameter("rain_contrast", contrast);
        _nearStreaks.SetShaderParameter("rain_contrast", contrast);
    }

    internal void SetLocalShower(CloudWind shower, Vector3 eye) =>
        SetLocalShower(shower, eye, shower.ShowerRainAt(eye * 0.001f, _wind), _wind);

    internal void SetLocalShower(CloudWind shower, Vector3 eye, float localRate, Vector2 columnWind)
    {
        const float metresToKm = 0.001f;
        _uniformRate = null;
        SetDropRate(localRate);
        float reach = 0.5f * _curtain.Size.X * metresToKm;
        bool nearby = shower.ShowerRainAt(eye * metresToKm, columnWind, reach) > 0;
        Visible = _curtain.Visible = nearby;
        if (!nearby) return;
        // Drop emission follows the eye. Froxels at the dry edge sample the tilted column at their own height.
        _bands.SetShaderParameter("shower_base_m", CloudWind.ShowerBaseKm / metresToKm);
        _bands.SetShaderParameter("rain_slope", columnWind / Weather.RainFallSpeed);
        _bands.SetShaderParameter("shower_centre_m", shower.CenterKm / metresToKm);
        _bands.SetShaderParameter("shower_radii_m", new Vector2(CloudWind.ShowerCoreKm, CloudWind.ShowerEdgeKm) / metresToKm);
        _bands.SetShaderParameter("downpour", shower.ShowerPeakRain * 0.01f);
    }

    public void BindShelter(TowerShelter shelter)
    {
        ArgumentNullException.ThrowIfNull(shelter);
        _shelters = new[] { shelter };
        SyncShelter();
    }

    public void BindShelters(ExposureField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        _shelters = field.Zones;
        SyncShelter();
    }

    private void SyncShelter()
    {
        bool changed = _publishedCount != _shelters.Count;
        for (int i = 0; i < _shelters.Count; i++)
        {
            var (cylinder, height) = _shelters[i].Envelope();
            changed |= cylinder != _cylinders[i] || height != _heights[i];
            _cylinders[i] = cylinder;
            _heights[i] = height;
        }
        if (!changed) return;
        _publishedCount = _shelters.Count;
        foreach (var material in new[] { _midStreaks, _nearStreaks, _bands })
        {
            material.SetShaderParameter("shelter_count", _publishedCount);
            material.SetShaderParameter("shelter_cylinders", _cylinders);
            material.SetShaderParameter("shelter_heights", _heights);
        }
    }

    public void SetSheltered(bool inside)
    {
        _midStreaks.SetShaderParameter("sheltered", inside);
        _nearStreaks.SetShaderParameter("sheltered", inside);
    }

    public void Follow(Vector3 eye, float delta)
    {
        if (!Visible)
        {
            _lastEye = null;
            return;
        }
        SyncShelter();
        GlobalPosition = SourceAbove(eye, MidBirthHeight, Weather.RainFallSpeed);
        _near.GlobalPosition = SourceAbove(eye, NearBirthHeight, NearFallSpeed);
        _curtain.GlobalPosition = eye;
        if (SpeedScale > 0 && Emitting && (_lastEye is not Vector3 previous || eye.DistanceSquaredTo(previous) > CameraCutMeters * CameraCutMeters))
        {
            Restart();
            _near.Restart();
        }
        if (SpeedScale > 0) _lastEye = Emitting ? eye : null;
        _bandDrift += _wind * (delta * BandTransport);
        _bandSeconds += delta;
        _bands.SetShaderParameter("band_seconds", (float)_bandSeconds);
        _midStreaks.SetShaderParameter("band_seconds", (float)_bandSeconds);
        _bands.SetShaderParameter("band_drift", _bandDrift);
        _midStreaks.SetShaderParameter("band_drift", _bandDrift);
    }

    private Vector3 SourceAbove(Vector3 eye, float height, float fallSpeed) =>
        eye + new Vector3(-_wind.X / fallSpeed, 1, -_wind.Y / fallSpeed) * height;
}
