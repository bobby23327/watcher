using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class LayeredRain : GpuParticles3D, IEnvironmentPlayback
{
    private static readonly StringName AirVelocityUniform = "air_velocity";
    private static readonly StringName BandDriftUniform = "band_drift";
    private static readonly StringName BandSecondsUniform = "band_seconds";
    private static readonly StringName DownpourUniform = "downpour";
    private static readonly StringName LaunchGlassFromHullUniform = "launch_glass_from_hull";
    private static readonly StringName LaunchGlassHalfSizeUniform = "launch_glass_half_size";
    private static readonly StringName LaunchRoofUniform = "launch_roof";
    private static readonly StringName RainContrastUniform = "rain_contrast";
    private static readonly StringName RainSlopeUniform = "rain_slope";
    private static readonly StringName ShelterCountUniform = "shelter_count";
    private static readonly StringName ShelterCylindersUniform = "shelter_cylinders";
    private static readonly StringName ShelterHeightsUniform = "shelter_heights";
    private static readonly StringName ShelteredUniform = "sheltered";
    private static readonly StringName ShowerBaseMUniform = "shower_base_m";
    private static readonly StringName ShowerCentreMUniform = "shower_centre_m";
    private static readonly StringName ShowerNeighborCountUniform = "shower_neighbor_count";
    private static readonly StringName ShowerNeighborsUniform = "shower_neighbors";
    private static readonly StringName ShowerRadiiMUniform = "shower_radii_m";
    private static readonly StringName[] BeamBandParameters = ["rain_noise", DownpourUniform, ShowerBaseMUniform,
        ShowerCentreMUniform, ShowerRadiiMUniform, ShowerNeighborCountUniform, ShowerNeighborsUniform,
        RainSlopeUniform, BandDriftUniform, BandSecondsUniform];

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
    private static readonly StringName LaunchCoverEnabled = "launch_cover_enabled";
    private static readonly StringName LaunchFromWorld = "launch_cover_from_world";
    private GpuParticles3D _near;
    private FogVolume _curtain;
    private ShaderMaterial _midStreaks, _nearStreaks, _bands;
    internal ShaderMaterial[] DropMotion { get; private set; }
    private readonly HashSet<ShaderMaterial> _coverReceivers = new();
    private readonly Dictionary<StringName, Variant> _bandParameters = new();
    private readonly Vector4[] _publishedShowers = new Vector4[Weather.MaxEventStorms];
    private PrecipitationCover _cover;
    internal (int Static, int Moving) CoverCaptureRequests => (_cover?.StaticCaptureRequests ?? 0, _cover?.MovingCaptureRequests ?? 0);
    private VoyageStreaming _voyageCoasts;
    private Node3D _voyageObstacles;
    private Node3D[] _movingRoofs = [];
    private Transform3D? _launchCoverPose;
    private ShaderMaterial _beam;
    private ShaderMaterial _shelfMist;
    private Vector2 _wind, _bandDrift, _chartOrigin;
    private Vector2? _publishedBandDrift;
    private float? _publishedBandSeconds;
    private OffshoreBeam _publishedBeacon;
    private double _bandSeconds;
    private Vector3? _lastEye;
    private float _dropRate = -1f;
    private float _contrast = -1f;
    private bool? _sheltered;
    private bool _windBound;
    private float? _uniformRate;
    private IReadOnlyList<TowerShelter> _shelters = Array.Empty<TowerShelter>();
    private readonly Vector4[] _cylinders = new Vector4[ExposureField.MaxShelters];
    private readonly float[] _heights = new float[ExposureField.MaxShelters];
    private int _publishedCount = -1;
    public float EnvironmentRate
    {
        set
        {
            if (_near.SpeedScale != value) _near.SpeedScale = value;
            if (SpeedScale != value) SpeedScale = value;
        }
    }
    internal Vector2 BandDrift => _bandDrift - _chartOrigin;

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
        SetLaunchDropParameter(LaunchGlassFromHullUniform, LaunchRainCover.GlassFromHull);
        SetLaunchDropParameter(LaunchGlassHalfSizeUniform, BoatWindscreen.PaneSize * 0.5f);
        SetLaunchDropParameter(LaunchRoofUniform, LaunchRainCover.Roof);
    }

    private static ShaderMaterial DrawMaterial(GpuParticles3D pool) =>
        (ShaderMaterial)((PrimitiveMesh)pool.DrawPass1).Material;

    internal void PublishBeacon(OffshoreBeam beam)
    {
        if (!Emitting) beam = default;
        if (beam == _publishedBeacon) return;
        beam.Apply(_midStreaks);
        beam.Apply(_nearStreaks);
        _publishedBeacon = beam;
    }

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
        using (value)
        {
            _midStreaks.SetShaderParameter(name, value);
            _nearStreaks.SetShaderParameter(name, value);
        }
    }

    public void BindPrecipitationCover(ShaderMaterial receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        if (_coverReceivers.Add(receiver)) _cover?.Publish(receiver);
    }

    public void UnbindPrecipitationCover(ShaderMaterial receiver)
    {
        if (!_coverReceivers.Remove(receiver)) return;
        receiver.SetShaderParameter(PrecipitationCover.CaptureUniform, Vector3.Zero);
        receiver.SetShaderParameter(PrecipitationCover.DepthUniform, default(Variant));
    }

    internal void BindMovingRoofs(Node3D[] roofs)
    {
        _cover?.SetMovingRoofs(roofs);
        _movingRoofs = (Node3D[])roofs.Clone();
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
        _cover.Refresh(eye, _wind);
    }

    public override void _ExitTree()
    {
        ClearSolarRainLighting();
        ClearRainField();
        ClearLaunchCover();
        _cover?.Dispose();
        _cover = null;
        foreach (var value in _bandParameters.Values) value.Dispose();
        _bandParameters.Clear();
        _publishedBandDrift = null;
        _publishedBandSeconds = null;
    }

    internal void BindBeam(ShaderMaterial beam)
    {
        ArgumentNullException.ThrowIfNull(beam);
        _beam = beam;
        foreach (var parameter in BeamBandParameters)
        {
            using var value = _bands.GetShaderParameter(parameter);
            _beam.SetShaderParameter(parameter, value);
        }
        BindPrecipitationCover(beam);
    }

    private void SetBand(StringName parameter, Variant value)
    {
        if (_bandParameters.TryGetValue(parameter, out var previous) && ShaderUniformValue.Same(previous, value))
        {
            value.Dispose();
            return;
        }
        previous.Dispose();
        _bandParameters[parameter] = value;
        WriteBand(parameter, value);
    }

    private void WriteBand(StringName parameter, Variant value)
    {
        _bands.SetShaderParameter(parameter, value);
        _midStreaks.SetShaderParameter(parameter, value);
        _nearStreaks.SetShaderParameter(parameter, value);
        _beam?.SetShaderParameter(parameter, value);
    }

    public void SetWind(Vector2 wind)
    {
        if (!wind.IsFinite()) throw new ArgumentOutOfRangeException(nameof(wind));
        if (_windBound && _wind == wind) return;
        _windBound = true;
        _wind = wind;
        foreach (var motion in DropMotion) motion.SetShaderParameter(AirVelocityUniform, wind);
        SetBand(RainSlopeUniform, wind / Weather.RainFallSpeed);
    }

    public void SetRainRate(float rate)
    {
        if (_neighborShowers != 0) SetNeighborShowers(null, 0);
        if (_uniformRate == rate) return;
        SetDropRate(rate);
        _uniformRate = rate;
        SetLayerVisibility(rate > 0f);
        SetBand(DownpourUniform, rate * 0.01f);
        SetBand(ShowerBaseMUniform, 0f);
        SetBand(RainSlopeUniform, _wind / Weather.RainFallSpeed);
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
        float midRatio = Mathf.Sqrt(fraction) * density;
        float nearRatio = Mathf.Pow(fraction, 0.72f) * density;
        if (AmountRatio != midRatio) AmountRatio = midRatio;
        if (_near.AmountRatio != nearRatio) _near.AmountRatio = nearRatio;
        bool emitting = rate > 0f;
        if (_near.Emitting != emitting) _near.Emitting = emitting;
        if (Emitting != emitting) Emitting = emitting;
        float contrast = Mathf.SmoothStep(0, 2.5f, rate);
        if (_contrast == contrast) return;
        _contrast = contrast;
        _midStreaks.SetShaderParameter(RainContrastUniform, contrast);
        _nearStreaks.SetShaderParameter(RainContrastUniform, contrast);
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
        SetLayerVisibility(nearby);
        // Drop emission follows the eye. Froxels at the dry edge sample the tilted column at their own height.
        SetBand(ShowerBaseMUniform, CloudWind.ShowerBaseKm / metresToKm);
        SetBand(RainSlopeUniform, columnWind / Weather.RainFallSpeed);
        SetBand(ShowerCentreMUniform, shower.CenterKm / metresToKm);
        SetBand(ShowerRadiiMUniform, new Vector2(CloudWind.ShowerCoreKm, CloudWind.ShowerEdgeKm) / metresToKm);
        SetBand(DownpourUniform, shower.ShowerPeakRain * 0.01f);
    }

    internal void SetNeighborShowers(Vector4[] showers, int count)
    {
        if ((uint)count > _publishedShowers.Length) throw new ArgumentOutOfRangeException(nameof(count));
        if (_neighborShowers != count) SetBand(ShowerNeighborCountUniform, count);
        if (count > 0)
        {
            var active = showers.AsSpan(0, count);
            if (_neighborShowers != count || !active.SequenceEqual(_publishedShowers.AsSpan(0, count)))
            {
                active.CopyTo(_publishedShowers);
                using Variant data = showers;
                WriteBand(ShowerNeighborsUniform, data);
            }
            SetLayerVisibility(true);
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
        material.SetShaderParameter(ShelterCountUniform, _publishedCount);
        material.SetShaderParameter(ShelterCylindersUniform, _cylinders);
        material.SetShaderParameter(ShelterHeightsUniform, _heights);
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
        if (_sheltered == inside) return;
        _sheltered = inside;
        _midStreaks.SetShaderParameter(ShelteredUniform, inside);
        _nearStreaks.SetShaderParameter(ShelteredUniform, inside);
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
        MoveLayer(this, SourceAbove(eye, MidBirthHeight, Weather.RainFallSpeed));
        MoveLayer(_near, SourceAbove(eye, NearBirthHeight, NearFallSpeed));
        MoveLayer(_curtain, eye);
        bool advancing = SpeedScale > 0f;
        bool emitting = Emitting;
        if (advancing && emitting && (_lastEye is not Vector3 previous || eye.DistanceSquaredTo(previous) > CameraCutMeters * CameraCutMeters))
        {
            Restart();
            _near.Restart();
        }
        if (advancing) _lastEye = emitting ? eye : null;
        _bandDrift += _wind * (delta * BandTransport);
        _bandSeconds += delta;
        PublishBandClock();
    }

    private void SetLayerVisibility(bool visible)
    {
        if (_curtain.Visible != visible) _curtain.Visible = visible;
        if (Visible != visible) Visible = visible;
    }

    private static void MoveLayer(Node3D layer, Vector3 position)
    {
        if (layer.GlobalPosition != position) layer.GlobalPosition = position;
    }

    private void PublishBandClock()
    {
        float seconds = (float)_bandSeconds;
        if (_publishedBandSeconds != seconds)
        {
            SetBand(BandSecondsUniform, seconds);
            _publishedBandSeconds = seconds;
        }
        PublishBandDrift();
    }

    internal void SetChartOrigin(Vector2 origin)
    {
        _chartOrigin = origin;
        PublishBandDrift();
    }

    private void PublishBandDrift()
    {
        var drift = BandDrift;
        if (_publishedBandDrift == drift) return;
        SetBand(BandDriftUniform, drift);
        _publishedBandDrift = drift;
    }

    private Vector3 SourceAbove(Vector3 eye, float height, float fallSpeed) =>
        eye + new Vector3(-_wind.X / fallSpeed, 1, -_wind.Y / fallSpeed) * height;
}
