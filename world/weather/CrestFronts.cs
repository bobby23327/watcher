using Godot;
using System;

[Tool]
public partial class CrestFronts : MultiMeshInstance3D
{
    private static readonly StringName OffshoreRiseMParameter = "offshore_rise_m";
    private static readonly StringName WindSeaDetailParameter = "wind_sea_detail";
    private static readonly StringName BreakupParameter = "breakup";
    private const float CalmCutoff = 0.992f;
    private const float MaximumEyeHeightM = 105.0f;
    private const float AerialFadeStartM = 72.0f;
    private const float RecenterJumpM = 48.0f;
    private const float SurveyWarmupS = 0.85f;
    private const float SpentSpillSupply = 0.30f;
    private static readonly StringName DomainParameter = "crest_front_domain";
    private static readonly StringName FieldParameter = "crest_front_field";
    private static readonly StringName CoastFrame = "coast_from_world";
    private static readonly StringName[] LipLighting =
    [
        "sea_sky_fill", "solar_direction", "sea_scatter_to_sun", "sea_scatter_irradiance", "sea_cloud_blend",
        "sea_cloud_active", "sea_cloud_earlier", "sea_cloud_later", "sea_cloud_domain_m", "island_solar_gain",
        "sea_cloud_center_xz", "sea_cloud_near_active", "sea_cloud_near_earlier", "sea_cloud_near_later",
        "sea_cloud_near_domain_m", "sea_cloud_near_blend",
        "sea_cloud_near_earlier_projection", "sea_cloud_near_later_projection",
        "sea_cloud_earlier_projection", "sea_cloud_later_projection",
        "sea_sky_bound", "sea_sky_previous", "sea_sky_current", "sea_sky_blend",
        "sea_sky_previous_ggx", "sea_sky_current_ggx", "sea_sky_previous_filtered", "sea_sky_current_filtered",
        "atmosphere_mode", "atmosphere_sky_view", "atmosphere_perceptual_palette"
    ];
    private static readonly StringName WallFront = "cloud_wall_front";
    private static readonly StringName[] WallInputs =
        ["cloud_wall_motion", "cloud_wall_light_carriers", "cloud_wall_moon_direction"];
    private bool _hadWall;
    private CrestFrontTracker _tracker;
    private Ocean _ocean;
    private CrestFrontField _field;
    private readonly CrestSegment[] _activeSegments = new CrestSegment[CrestFrontTracker.Capacity];
    private readonly CrestSegment[] _rollingTips = new CrestSegment[CrestFrontTracker.Capacity];
    private float[] _lipInstances;
    private int _lipStride;
    private ShaderMaterial _lip;
    internal ShaderMaterial SkyReflectionMaterial => _lip;
    private ShaderMaterial _beachLip;
    private OceanShaderParameters _lipParameters, _beachParameters;
    private MultiMesh _beachRibbons;
    private WaveParticles _localWaves;
    private bool _surfaceFieldsBound;
    private readonly ulong[] _lipRevisions = new ulong[3], _beachRevisions = new ulong[3];
    private ulong _lipWaveRevision, _beachWaveRevision;
    private bool _frontMaskPublished;
    internal bool DrawBeachRollers { get; set; } = true;
    private static readonly StringName[] StaticSurfaceInputs =
    [
        "orbital_steepness", "shoreline_extent", "fft_sea_field", "particle_wave_field",
        "coastal_grid", "coastal_bed", "swell_shelter_domain", "swell_shelter_field", "u_CoastBounds", "u_BarrierMap", "u_PitWaveSupport", "shore_backwash_grid", "shore_backwash"
    ];
    private static readonly StringName[] AnimatedSurfaceInputs =
    [
        ..CrossSea.ShaderInputs,
        "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings", "voyage_grid_center",
        "ocean_wind", "wave_clock", "wave_scale", "squall", "fft_snapshot_timing", "fft_sea_gains", "fft_domain_m", "fft_detail_scale_m", "fft_detail_rms_m", "fft_swell_peak_m",
        "particle_wave_times", "particle_wave_gain", "swell_shelter_blend", "u_TideLevel", "u_WaveEnvelope", "u_TidePoolDebugMode", "shore_backwash_blend"
    ];
    private static readonly StringName[] VoyageSurfaceInputs =
    [
        "voyage_open_water", "voyage_shelf",
        "voyage_shelf_domain", "voyage_shelf_axes"
    ];
    public enum ClockChange { Continuous, Seek }
    internal enum ResetReason { None, FirstObservation, Seek, Rewind, ObserverChanged, ObserverMoved, Calm, NoWaves, NoObserver, Aerial, Resumed }
    private enum SurveyState { Unobserved, Active, Suspended }
    internal ResetReason LastResetReason { get; private set; }
    private SurveyState _state;
    private ulong _observerId;
    private Vector3I _surveyWork;
    private float _lastClock;
    private float _firstObservation;
    private Vector2 _lastEye;
    private bool _voyageSoundings;

    internal void EnableVoyageSoundings(Func<Vector2, float> depthAt, Func<Vector2, float> riseHeightAt = null)
    {
        _tracker.EnableVoyageSoundings(depthAt, riseHeightAt);
        _voyageSoundings = true;
    }

    internal void SetWindHeading(Vector2 heading) => _tracker.SetWindHeading(heading);

    internal void SetOffshoreRise(float meters)
    {
        _tracker.OffshoreRiseMeters = meters;
        _lip.SetShaderParameter(OffshoreRiseMParameter, meters);
        _beachLip.SetShaderParameter(OffshoreRiseMParameter, meters);
    }

    public void Setup(Vector2 wind, float steepness, ShaderMaterial water, CoastalBathymetry bed)
        => Setup(wind, steepness, water, bed, null);

    internal void Setup(Vector2 wind, float steepness, ShaderMaterial water, CoastalBathymetry bed,
        Func<Vector2, float, Vector3> publishedSurface, WaveParticles localWaves = null)
    {
        ArgumentNullException.ThrowIfNull(water);
        _ocean = GetParent() as Ocean;
        _tracker = new CrestFrontTracker(wind, steepness, bed, publishedSurface, UsePublishedSurfaceAt);
        _state = SurveyState.Unobserved;
        LastResetReason = ResetReason.None;
        _field = new CrestFrontField();
        _lip = MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("A spilling crest requires its water material.");
        BindBeachRollers(water);
        _lipParameters = OceanShaderParameters.For(_lip);
        _beachParameters = OceanShaderParameters.For(_beachLip);
        _ocean?.BindHillMaterial(_lip);
        _ocean?.BindHillMaterial(_beachLip);
        _localWaves = localWaves;
        _surfaceFieldsBound = false;
        Array.Clear(_lipRevisions);
        Array.Clear(_beachRevisions);
        _lipWaveRevision = _beachWaveRevision = 0;
        _frontMaskPublished = false;
        PrepareLipInstances();
        using var windDetail = water.GetShaderParameter(WindSeaDetailParameter);
        _lip.SetShaderParameter(WindSeaDetailParameter, windDetail);
        OceanShaderParameters.For(water).Set(FieldParameter, _field.Texture);
        OceanShaderParameters.For(water).Set(DomainParameter, Vector4.Zero);
    }

    private void PrepareLipInstances()
    {
        var mesh = Multimesh;
        if (mesh is not { TransformFormat: MultiMesh.TransformFormatEnum.Transform3D, UseCustomData: true, Mesh: not null })
            throw new InvalidOperationException("Crest lips require 3D transforms, custom data and a section mesh.");
        mesh.InstanceCount = CrestFrontTracker.Capacity;
        mesh.VisibleInstanceCount = 0;
        _lipStride = ShoreCrestEnds.TransformFloats + ShoreCrestEnds.ColorFloats * (mesh.UseColors ? 2 : 1);
        var previous = mesh.Buffer;
        int size = CrestFrontTracker.Capacity * _lipStride;
        _lipInstances = previous.Length == size ? previous : new float[size];
    }

    private bool UsePublishedSurfaceAt(Vector2 source)
    {
        if (_ocean?.HasVoyageWaveShelterAt(source) == true) return true;
        if (_ocean?.HillSurfaceActive != true) return false;
        var config = _ocean.HillConfig;
        if (config.WaveFreqScale != 1f || config.WaveAmpScale != 1f || config.WaveSteepness != 1f)
            return _ocean.HillWaveControlMask(source) > 0f;
        return _ocean.SampleHillField(source) != Vector4.Zero;
    }

    private void BindBeachRollers(ShaderMaterial water)
    {
        var beach = GetNode<MultiMeshInstance3D>("BeachRollers");
        _beachRibbons = beach.Multimesh;
        if (_beachRibbons is not { UseColors: true, UseCustomData: true, Mesh: not null })
            throw new InvalidOperationException("Beach rollers require endpoint headings, energies, ages and a section mesh.");
        _beachLip = beach.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("Beach rollers require a shader material.");
        _beachRibbons.VisibleInstanceCount = 0;
        using var breakup = water.GetShaderParameter(BreakupParameter);
        using var windDetail = water.GetShaderParameter(WindSeaDetailParameter);
        _beachLip.SetShaderParameter(BreakupParameter, breakup);
        _beachLip.SetShaderParameter(WindSeaDetailParameter, windDetail);
    }

    public string GetResetReason() => LastResetReason.ToString();
    public Vector3I GetSurveyWork() => _surveyWork;

    public void UpdateFronts(Camera3D eye, float clock, Vector2 weather, float scale, FftSea sea, ShaderMaterial water,
        ClockChange change = ClockChange.Continuous, float tideLevel = 0f)
    {
        ValidateObservation(clock, weather, scale, change, tideLevel);
        LastResetReason = ResetReason.None;
        _surveyWork = Vector3I.Zero;
        var suspension = SuspensionReason(eye, weather.Y, _ocean?.HillMacroOnly == true ? 0.0f : scale);
        if (suspension != ResetReason.None)
        {
            Suspend(suspension, water);
            return;
        }
        var local = ToLocal(eye.GlobalPosition);
        var position = new Vector2(local.X, local.Z);
        Vector4 hill = _ocean?.SampleHillField(position) ?? default;
        float eyeHeight = local.Y - _tracker.MeanHeightAt(position) - hill.X;
        if (eyeHeight >= MaximumEyeHeightM)
        {
            Suspend(ResetReason.Aerial, water);
            return;
        }
        if (BeginObservation(eye.GetInstanceId(), position, clock, change))
        {
            _tracker.TideLevel = tideLevel;
            _tracker.Survey(position, clock, scale, weather.X, sea);
            _surveyWork = _tracker.LastSurveyWork;
        }
        float coverage = Mathf.SmoothStep(0.0f, SurveyWarmupS, clock - _firstObservation) * (1.0f - weather.Y);
        coverage *= 1.0f - Mathf.SmoothStep(AerialFadeStartM, MaximumEyeHeightM, eyeHeight);
        DrawSegments(position, clock, weather.X, coverage, water);
    }

    private void ValidateObservation(float clock, Vector2 weather, float scale, ClockChange change, float tideLevel)
    {
        if (_tracker == null) throw new InvalidOperationException("Set up the crest survey before advancing it.");
        if (!float.IsFinite(clock) || clock < 0) throw new ArgumentOutOfRangeException(nameof(clock));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One)) throw new ArgumentOutOfRangeException(nameof(weather));
        if (!float.IsFinite(scale) || scale < 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (!float.IsFinite(tideLevel)) throw new ArgumentOutOfRangeException(nameof(tideLevel));
        if (change is not (ClockChange.Continuous or ClockChange.Seek)) throw new ArgumentOutOfRangeException(nameof(change));
    }

    private static ResetReason SuspensionReason(Camera3D eye, float calm, float scale)
    {
        if (!GodotObject.IsInstanceValid(eye)) return ResetReason.NoObserver;
        if (calm >= CalmCutoff) return ResetReason.Calm;
        return scale == 0.0f ? ResetReason.NoWaves : ResetReason.None;
    }

    private bool BeginObservation(ulong observerId, Vector2 position, float clock, ClockChange change)
    {
        LastResetReason = ObservationReason(observerId, position, clock, change);
        bool survey = LastResetReason != ResetReason.None || clock > _lastClock;
        if (LastResetReason != ResetReason.None)
        {
            _tracker.Reset();
            _firstObservation = clock;
        }
        _state = SurveyState.Active;
        _observerId = observerId;
        _lastClock = clock;
        _lastEye = position;
        return survey;
    }

    private ResetReason ObservationReason(ulong observerId, Vector2 position, float clock, ClockChange change)
    {
        if (change == ClockChange.Seek) return ResetReason.Seek;
        if (_state == SurveyState.Unobserved) return ResetReason.FirstObservation;
        if (_state == SurveyState.Suspended) return ResetReason.Resumed;
        if (clock < _lastClock) return ResetReason.Rewind;
        if (_observerId != observerId) return ResetReason.ObserverChanged;
        return position.DistanceTo(_lastEye) > RecenterJumpM ? ResetReason.ObserverMoved : ResetReason.None;
    }

    private void Suspend(ResetReason reason, ShaderMaterial water)
    {
        if (_state == SurveyState.Suspended) return;
        LastResetReason = reason;
        _state = SurveyState.Suspended;
        _tracker.Reset();
        Multimesh.VisibleInstanceCount = 0;
        _beachRibbons.VisibleInstanceCount = 0;
        ClearMask(water);
    }

    private void DrawSegments(Vector2 eye, float clock, float storm, float coverage, ShaderMaterial water)
    {
        int count = CollectSegments(eye, clock, storm, coverage, out var nearest);
        if (_voyageSoundings && !DrawBeachRollers && count == 0)
        {
            Multimesh.VisibleInstanceCount = 0;
            _beachRibbons.VisibleInstanceCount = 0;
            ClearMask(water);
            return;
        }
        _field.Begin(eye, nearest);
        DrawLips(count);
        int beachCount = DrawBeachRollers && _localWaves != null ? _localWaves.DrawBreakers(_beachRibbons, _field, eye, coverage) : 0;
        _beachRibbons.VisibleInstanceCount = beachCount;
        OceanShaderParameters.For(water).Set(DomainParameter, _field.Publish(coverage));
        _frontMaskPublished = true;
        if (count > 0 || beachCount > 0) SyncLip(water, count > 0, beachCount > 0);
    }

    private void DrawLips(int count)
    {
        for (int i = 0; i < count; i++)
        {
            var segment = _activeSegments[i];
            var tip = _rollingTips[i];
            _field.Stamp(segment with { Strength = segment.Strength * SpentSpillSupply });
            _field.Stamp(tip);
            PackLip(i, tip);
        }
        if (count > 0) Multimesh.Buffer = _lipInstances;
        Multimesh.VisibleInstanceCount = count;
    }

    private void ClearMask(ShaderMaterial water)
    {
        if (!_frontMaskPublished) return;
        _frontMaskPublished = false;
        _field.Begin(_lastEye);
        OceanShaderParameters.For(water).Set(DomainParameter, _field.Publish(0f));
    }

    private int CollectSegments(Vector2 eye, float clock, float storm, float coverage, out Vector2 nearest)
    {
        nearest = eye;
        float best = float.PositiveInfinity;
        int count = 0;
        for (int i = 0; i < CrestFrontTracker.Capacity; i++)
        {
            if (!_tracker.TrySegment(i, clock, storm, coverage, out var segment)) continue;
            var tip = segment.RollingTip();
            if (_ocean != null && _ocean.VoyageSolidCoverageAt(tip.Center) > 0.65f) continue;
            _activeSegments[count] = segment;
            _rollingTips[count++] = tip;
            var offset = (tip.Center - eye).Abs();
            float distance = Mathf.Max(offset.X, offset.Y);
            if (distance >= best) continue;
            best = distance;
            nearest = tip.Center;
        }
        return count;
    }

    private void PackLip(int index, CrestSegment segment)
    {
        var along = new Vector3(segment.Tangent.X, 0.0f, segment.Tangent.Y) * segment.HalfLength;
        var across = new Vector3(segment.Normal.X, 0.0f, segment.Normal.Y) * segment.Width;
        float level = _tracker.MeanHeightAt(segment.Center) + (_ocean?.SampleHillField(segment.Center).X ?? 0f);
        var root = new Vector3(segment.Center.X, level, segment.Center.Y);
        int at = index * _lipStride;
        ShoreCrestEnds.PackTransform(_lipInstances.AsSpan(at), new(new Basis(along, Vector3.Up, across), root));
        ShoreCrestEnds.PackColor(_lipInstances.AsSpan(at + _lipStride - ShoreCrestEnds.ColorFloats),
            new(segment.Strength, segment.Bend, segment.Seed, segment.Progress));
    }

    private void SyncLip(ShaderMaterial water, bool lip, bool beach)
    {
        CopyWallLighting(water);
        foreach (var parameter in LipLighting) CopyParameter(water, parameter, lip, beach);
        if (_ocean != null)
        {
            if (lip) BindPublishedSurface(_lipParameters, _lipRevisions, ref _lipWaveRevision);
            if (beach) BindPublishedSurface(_beachParameters, _beachRevisions, ref _beachWaveRevision);
        }
        else BindStandaloneSurface(water, lip, beach);
    }

    private void BindPublishedSurface(OceanShaderParameters pass, ulong[] revisions, ref ulong waveRevision)
    {
        var source = _ocean.WaterParameters;
        source.CopyTo(pass, StaticSurfaceInputs, ref revisions[0]);
        source.CopyTo(pass, AnimatedSurfaceInputs, ref revisions[1]);
        if (_voyageSoundings) source.CopyTo(pass, VoyageSurfaceInputs, ref revisions[2]);
        if (source.TryGet<Transform3D>(CoastFrame, out var pose)) pass.Set(CoastFrame, pose);
        _ocean.BindSeaSurfaceWaves(pass, ref waveRevision);
    }

    private void BindStandaloneSurface(ShaderMaterial water, bool lip, bool beach)
    {
        if (lip) Ocean.SyncSeaSurfaceWaves(water, (ShaderMaterial)MaterialOverride);
        if (beach) Ocean.SyncSeaSurfaceWaves(water, _beachLip);
        CopyParameter(water, CoastFrame, lip, beach);
        if (!_surfaceFieldsBound)
        {
            foreach (StringName parameter in StaticSurfaceInputs)
                CopyParameter(water, parameter);
            _surfaceFieldsBound = true;
        }
        foreach (StringName parameter in AnimatedSurfaceInputs)
            CopyParameter(water, parameter, lip, beach);
        if (_voyageSoundings)
            foreach (var parameter in VoyageSurfaceInputs)
                CopyParameter(water, parameter, lip, beach);
    }

    private void CopyWallLighting(ShaderMaterial water)
    {
        using var front = water.GetShaderParameter(WallFront);
        bool active = front.VariantType == Variant.Type.Vector4 && front.AsVector4().W > 0f;
        if (!active && !_hadWall) return;
        _hadWall = active;
        _lipParameters.SetVariant(WallFront, front);
        _beachParameters.SetVariant(WallFront, front);
        foreach (var name in WallInputs) CopyParameter(water, name);
    }

    private void CopyParameter(ShaderMaterial water, StringName parameter, bool lip = true, bool beach = true)
    {
        using var value = water.GetShaderParameter(parameter);
        if (lip) _lipParameters.SetVariant(parameter, value);
        if (beach) _beachParameters.SetVariant(parameter, value);
    }
}
