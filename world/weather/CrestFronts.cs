using Godot;
using System;

[Tool]
public partial class CrestFronts : MultiMeshInstance3D
{
    private const float CalmCutoff = 0.992f;
    private const float ResetGapS = 0.65f;
    private const float MaximumEyeHeightM = 105.0f;
    private const float AerialFadeStartM = 72.0f;
    private const float RecenterJumpM = 48.0f;
    private const float SurveyWarmupS = 0.85f;
    private const float SpentSpillSupply = 0.30f;
    private static readonly StringName DomainParameter = "crest_front_domain";
    private static readonly StringName FieldParameter = "crest_front_field";
    private static readonly StringName[] LipLighting =
    [
        "sea_sky_fill", "solar_direction", "sea_scatter_to_sun", "sea_cloud_blend",
        "sea_cloud_active", "sea_cloud_earlier", "sea_cloud_later", "sea_cloud_domain_m", "island_solar_gain",
        "sea_sky_bound", "sea_sky_previous", "sea_sky_current", "sea_sky_blend"
    ];
    private CrestFrontTracker _tracker;
    private CrestFrontField _field;
    private ShaderMaterial _lip;
    private bool _surfaceFieldsBound;
    private static readonly StringName[] StaticSurfaceInputs =
    [
        "orbital_steepness", "shoreline_extent", "fft_sea_field", "particle_wave_field",
        "coastal_bed", "swell_shelter_domain", "swell_shelter_field"
    ];
    private static readonly StringName[] AnimatedSurfaceInputs =
    [
        "ocean_wind", "wave_clock", "wave_scale", "squall", "fft_sea_times", "fft_sea_gains", "fft_swell_peak_m",
        "particle_wave_times", "particle_wave_gain", "swell_shelter_blend"
    ];
    private float _lastClock = -1.0f;
    private float _firstObservation;
    private Vector2 _lastEye;

    internal void SetWindHeading(Vector2 heading) => _tracker.SetWindHeading(heading);

    internal void SetOffshoreRise(float meters)
    {
        _tracker.OffshoreRiseMeters = meters;
        _lip.SetShaderParameter("offshore_rise_m", meters);
    }

    public void Setup(Vector2 wind, float steepness, ShaderMaterial water, CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(water);
        _tracker = new CrestFrontTracker(wind, steepness, bed);
        _field = new CrestFrontField();
        _lip = MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("A spilling crest requires its water material.");
        _surfaceFieldsBound = false;
        Multimesh.InstanceCount = CrestFrontTracker.Capacity;
        Multimesh.VisibleInstanceCount = 0;
        _lip.SetShaderParameter("breakup", water.GetShaderParameter("breakup"));
        _lip.SetShaderParameter("wind_sea_detail", water.GetShaderParameter("wind_sea_detail"));
        water.SetShaderParameter(FieldParameter, _field.Texture);
        water.SetShaderParameter(DomainParameter, Vector4.Zero);
    }

    public void UpdateFronts(Camera3D eye, float clock, Vector2 weather, float scale, FftSea sea, ShaderMaterial water)
    {
        if (_tracker == null) throw new InvalidOperationException("Set up the crest survey before advancing it.");
        if (!(float.IsFinite(clock) && clock >= 0.0f && weather.IsFinite() && float.IsFinite(scale) && scale >= 0.0f))
            throw new ArgumentOutOfRangeException(nameof(clock), "Crest time, weather and sea scale must be valid.");
        if (!GodotObject.IsInstanceValid(eye) || weather.Y >= CalmCutoff || scale == 0.0f)
        {
            Suspend(water);
            return;
        }
        var position = new Vector2(eye.GlobalPosition.X, eye.GlobalPosition.Z);
        float eyeHeight = eye.GlobalPosition.Y - _tracker.MeanHeightAt(position);
        if (eyeHeight >= MaximumEyeHeightM)
        {
            Suspend(water);
            return;
        }
        RecenterSurvey(position, clock);
        _tracker.Survey(position, clock, scale, weather.X, sea);
        float coverage = Mathf.SmoothStep(0.0f, SurveyWarmupS, clock - _firstObservation) * (1.0f - weather.Y);
        coverage *= 1.0f - Mathf.SmoothStep(AerialFadeStartM, MaximumEyeHeightM, eyeHeight);
        DrawSegments(position, clock, weather.X, coverage, water);
    }

    private void RecenterSurvey(Vector2 position, float clock)
    {
        if (_lastClock < 0.0f || clock < _lastClock || clock - _lastClock > ResetGapS || position.DistanceTo(_lastEye) > RecenterJumpM)
        {
            _tracker.Reset();
            _firstObservation = clock;
        }
        _lastClock = clock;
        _lastEye = position;
    }

    private void Suspend(ShaderMaterial water)
    {
        if (_lastClock < 0.0f) return;
        _lastClock = -1.0f;
        _tracker.Reset();
        Multimesh.VisibleInstanceCount = 0;
        _field.Begin(_lastEye);
        water.SetShaderParameter(DomainParameter, _field.Publish(0.0f));
    }

    private void DrawSegments(Vector2 eye, float clock, float storm, float coverage, ShaderMaterial water)
    {
        _field.Begin(eye);
        int count = 0;
        for (int i = 0; i < CrestFrontTracker.Capacity; i++)
        {
            if (!_tracker.TrySegment(i, clock, storm, coverage, out var segment)) continue;
            var tip = segment.RollingTip();
            _field.Stamp(segment with { Strength = segment.Strength * SpentSpillSupply });
            _field.Stamp(tip);
            SetInstance(count++, tip);
        }
        Multimesh.VisibleInstanceCount = count;
        water.SetShaderParameter(DomainParameter, _field.Publish(coverage));
        if (count > 0) SyncLip(water);
    }

    private void SetInstance(int index, CrestSegment segment)
    {
        var along = new Vector3(segment.Tangent.X, 0.0f, segment.Tangent.Y) * segment.HalfLength;
        var across = new Vector3(segment.Normal.X, 0.0f, segment.Normal.Y) * segment.Width;
        var root = new Vector3(segment.Center.X, _tracker.MeanHeightAt(segment.Center), segment.Center.Y);
        Multimesh.SetInstanceTransform(index, new Transform3D(new Basis(along, Vector3.Up, across), root));
        Multimesh.SetInstanceCustomData(index, new Color(segment.Strength, segment.Bend, segment.Seed, 0.0f));
    }

    private void SyncLip(ShaderMaterial water)
    {
        foreach (var parameter in LipLighting)
            _lip.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        if (!_surfaceFieldsBound)
        {
            foreach (StringName parameter in StaticSurfaceInputs)
                _lip.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
            _surfaceFieldsBound = true;
        }
        foreach (StringName parameter in AnimatedSurfaceInputs)
            _lip.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
    }
}
