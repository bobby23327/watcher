using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class LayeredRain : GpuParticles3D, IEnvironmentPlayback
{
    [Export] public Shader[] TransparentOnlyShaders { get; set; } = [];
    private const float MidBirthHeight = 16f;
    private const float NearBirthHeight = 5f;
    internal const float ShowerViewKm = 0.112f;
    private int _neighborShowers;
    private const float NearFallSpeed = 15f;
    private const float CameraCutMeters = 24f;
    private const float BandTransport = 0.36f;
    private const float LightRainRate = 6f;
    private const float DenseRainRate = 40f;
    private static readonly Transform3D LaunchGlassFromHull = new Transform3D(new Basis(Vector3.Right, 0.2254f),
        new Vector3(-0.25f, 2.1905143f, -0.7351889f)).AffineInverse();
    private static readonly Vector4 LaunchRoof = new(2.96f, -1.28f, 1.27f, 1.22f);
    private static readonly StringName LaunchCoverEnabled = "launch_cover_enabled";
    private static readonly StringName LaunchFromWorld = "launch_cover_from_world";
    private GpuParticles3D _near;
    private FogVolume _curtain;
    private ShaderMaterial _midStreaks, _nearStreaks, _bands;
    internal ShaderMaterial[] DropMotion { get; private set; }
    private readonly HashSet<ShaderMaterial> _coverReceivers = new();
    private PrecipitationCover _cover;
    internal (int Static, int Moving) CoverCaptureRequests => (_cover?.StaticCaptureRequests ?? 0, _cover?.MovingCaptureRequests ?? 0);
    private VoyageStreaming _voyageCoasts;
    private Node3D _voyageObstacles;
    private Node3D[] _movingRoofs = [];
    private (Transform3D Pose, bool Visible)[] _roofStates = [];
    private bool _dirtyCover = true;
    private Transform3D? _launchCoverPose;
    private ShaderMaterial _beam;
    private ShaderMaterial _shelfMist;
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
        DropMotion = [(ShaderMaterial)ProcessMaterial, (ShaderMaterial)_near.ProcessMaterial];
        BindPrecipitationCover(_midStreaks);
        BindPrecipitationCover(_nearStreaks);
        BindPrecipitationCover(_bands);
        SetLaunchDropParameter("launch_glass_from_hull", LaunchGlassFromHull);
        SetLaunchDropParameter("launch_glass_half_size", BoatWindscreen.PaneSize * 0.5f);
        SetLaunchDropParameter("launch_roof", LaunchRoof);
    }

    private static ShaderMaterial DrawMaterial(GpuParticles3D pool) =>
        (ShaderMaterial)((PrimitiveMesh)pool.DrawPass1).Material;

    internal void SetLaunchCover(Transform3D boatPose)
    {
        if (!boatPose.IsFinite() || Mathf.IsZeroApprox(boatPose.Basis.Determinant()))
            throw new ArgumentOutOfRangeException(nameof(boatPose));
        if (_launchCoverPose == boatPose) return;
        SetLaunchDropParameter(LaunchFromWorld, boatPose.AffineInverse());
        if (!_launchCoverPose.HasValue) SetLaunchDropParameter(LaunchCoverEnabled, true);
        _launchCoverPose = boatPose;
    }

    internal void ClearLaunchCover()
    {
        if (!_launchCoverPose.HasValue) return;
        SetLaunchDropParameter(LaunchCoverEnabled, false);
        _launchCoverPose = null;
    }

    private void SetLaunchDropParameter(StringName name, Variant value)
    {
        _midStreaks.SetShaderParameter(name, value);
        _nearStreaks.SetShaderParameter(name, value);
    }

    public void BindPrecipitationCover(ShaderMaterial receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        if (_coverReceivers.Add(receiver)) _cover?.Publish(receiver);
    }

    public void UnbindPrecipitationCover(ShaderMaterial receiver)
    {
        if (!_coverReceivers.Remove(receiver)) return;
        receiver.SetShaderParameter("rain_capture", Vector3.Zero);
        receiver.SetShaderParameter("precipitation_depth", default(Variant));
    }

    internal void BindMovingRoofs(Node3D[] roofs)
    {
        _cover?.SetMovingRoofs(roofs);
        _movingRoofs = (Node3D[])roofs.Clone();
        _roofStates = new (Transform3D, bool)[roofs.Length];
        _dirtyCover = true;
    }

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        ArgumentNullException.ThrowIfNull(coasts);
        if (_voyageCoasts == coasts) return;
        if (_voyageCoasts != null) throw new InvalidOperationException("Rain already has a voyage scope.");
        if (!IsInsideTree() || !coasts.IsInsideTree() || coasts.GetWorld3D() != GetWorld3D())
            throw new ArgumentException("Voyage coasts must share the rain world.", nameof(coasts));
        _cover?.BindVoyageCoasts(coasts);
        _voyageCoasts = coasts;
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        if (coasts == null || _voyageCoasts != coasts) return;
        _cover?.UnbindVoyageCoasts(coasts);
        _voyageCoasts = null;
    }

    private PrecipitationCover CreateCover()
    {
        var cover = new PrecipitationCover(this, _coverReceivers, TransparentOnlyShaders, _movingRoofs);
        if (_voyageCoasts != null) cover.BindVoyageCoasts(_voyageCoasts);
        if (IsInstanceValid(_voyageObstacles)) cover.TrackVoyageObstacles(_voyageObstacles);
        return cover;
    }

    internal void TrackVoyageObstacles(Node3D scope)
    {
        _voyageObstacles = scope;
        _cover?.TrackVoyageObstacles(scope);
    }

    private void RefreshCover(Vector3 eye)
    {
        // Follow also runs when the eye is dry but the distant rain curtain is visible.
        if (RenderingServer.GetRenderingDevice() == null) return;
        _cover ??= CreateCover();
        for (int i = 0; i < _movingRoofs.Length; i++)
        {
            var roof = _movingRoofs[i];
            bool present = IsInstanceValid(roof) && roof.IsInsideTree() && !roof.IsQueuedForDeletion();
            var state = (present ? roof.GlobalTransform : Transform3D.Identity, present && roof.IsVisibleInTree());
            _dirtyCover |= _roofStates[i] != state;
            _roofStates[i] = state;
        }
        _cover.Refresh(eye, _wind, _dirtyCover);
        _dirtyCover = false;
    }

    public override void _ExitTree()
    {
        ClearSolarRainLighting();
        ClearRainField();
        ClearLaunchCover();
        _cover?.Dispose();
        _cover = null;
        _dirtyCover = true;
    }

    internal void BindBeam(ShaderMaterial beam)
    {
        ArgumentNullException.ThrowIfNull(beam);
        _beam = beam;
        foreach (string parameter in new[] { "rain_noise", "downpour", "shower_base_m", "shower_centre_m",
            "shower_radii_m", "shower_neighbor_count", "shower_neighbors", "rain_slope", "band_drift", "band_seconds" })
            _beam.SetShaderParameter(parameter, _bands.GetShaderParameter(parameter));
        BindPrecipitationCover(beam);
    }

    private void SetBand(StringName parameter, Variant value)
    {
        _bands.SetShaderParameter(parameter, value);
        _midStreaks.SetShaderParameter(parameter, value);
        _nearStreaks.SetShaderParameter(parameter, value);
        _beam?.SetShaderParameter(parameter, value);
    }

    public void SetWind(Vector2 wind)
    {
        if (!wind.IsFinite()) throw new ArgumentOutOfRangeException(nameof(wind));
        _wind = wind;
        foreach (var motion in DropMotion) motion.SetShaderParameter("air_velocity", wind);
        SetBand("rain_slope", wind / Weather.RainFallSpeed);
    }

    public void SetRainRate(float rate)
    {
        if (_neighborShowers != 0) SetNeighborShowers(null, 0);
        if (_uniformRate == rate) return;
        SetDropRate(rate);
        _uniformRate = rate;
        Visible = _curtain.Visible = rate > 0;
        SetBand("downpour", rate * 0.01f);
        SetBand("shower_base_m", 0f);
        SetBand("rain_slope", _wind / Weather.RainFallSpeed);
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
        // Drop emission follows the eye. Froxels at the dry edge sample the tilted column at their own height.
        SetBand("shower_base_m", CloudWind.ShowerBaseKm / metresToKm);
        SetBand("rain_slope", columnWind / Weather.RainFallSpeed);
        SetBand("shower_centre_m", shower.CenterKm / metresToKm);
        SetBand("shower_radii_m", new Vector2(CloudWind.ShowerCoreKm, CloudWind.ShowerEdgeKm) / metresToKm);
        SetBand("downpour", shower.ShowerPeakRain * 0.01f);
    }

    internal void SetNeighborShowers(Vector4[] showers, int count)
    {
        if (_neighborShowers != count) SetBand("shower_neighbor_count", count);
        if (count > 0)
        {
            SetBand("shower_neighbors", showers);
            Visible = _curtain.Visible = true;
        }
        _neighborShowers = count;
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
        PublishShelters(_midStreaks);
        PublishShelters(_nearStreaks);
        PublishShelters(_bands);
        if (_shelfMist != null) PublishShelters(_shelfMist);
    }

    private void PublishShelters(ShaderMaterial material)
    {
        material.SetShaderParameter("shelter_count", _publishedCount);
        material.SetShaderParameter("shelter_cylinders", _cylinders);
        material.SetShaderParameter("shelter_heights", _heights);
    }

    internal void BindShelfMist(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (_shelfMist != null) throw new InvalidOperationException("The rain field already has a shelf-mist receiver.");
        SyncShelter();
        _shelfMist = material;
        PublishShelters(material);
        BindPrecipitationCover(material);
    }

    internal void UnbindShelfMist(ShaderMaterial material)
    {
        if (_shelfMist != material) throw new InvalidOperationException("The shelf mist belongs to a different rain field.");
        UnbindPrecipitationCover(material);
        _shelfMist = null;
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
            if (_shelfMist != null) SyncShelter();
            return;
        }
        SyncShelter();
        RefreshCover(eye);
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
        SetBand("band_seconds", (float)_bandSeconds);
        SetBand("band_drift", _bandDrift);
    }

    private Vector3 SourceAbove(Vector3 eye, float height, float fallSpeed) =>
        eye + new Vector3(-_wind.X / fallSpeed, 1, -_wind.Y / fallSpeed) * height;
}
