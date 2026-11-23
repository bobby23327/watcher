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
    private static readonly StringName DomainParameter = "crest_front_domain";
    private static readonly StringName FieldParameter = "crest_front_field";
    private static readonly StringName[] LipLighting =
    [
        "sea_sky_fill", "solar_direction", "sea_scatter_to_sun", "sea_cloud_blend",
        "sea_cloud_active", "sea_cloud_earlier", "sea_cloud_later", "sea_cloud_domain_m"
    ];
    private CrestFrontTracker _tracker;
    private CrestFrontField _field;
    private ShaderMaterial _lip;
    private float _lastClock = -1.0f;
    private float _firstObservation;
    private Vector2 _lastEye;

    public void Setup(Vector2 wind, float steepness, ShaderMaterial water, CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(water);
        _tracker = new CrestFrontTracker(wind, steepness, bed);
        _field = new CrestFrontField();
        _lip = MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("A spilling crest requires its water material.");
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
        if (!GodotObject.IsInstanceValid(eye) || weather.Y >= CalmCutoff || scale == 0.0f || eye.GlobalPosition.Y >= MaximumEyeHeightM)
        {
            Suspend(water);
            return;
        }
        var position = new Vector2(eye.GlobalPosition.X, eye.GlobalPosition.Z);
        if (_lastClock < 0.0f || clock < _lastClock || clock - _lastClock > ResetGapS || position.DistanceTo(_lastEye) > RecenterJumpM)
        {
            _tracker.Reset();
            _firstObservation = clock;
        }
        _lastClock = clock;
        _lastEye = position;
        _tracker.Survey(position, clock, scale, weather.X, sea);
        float coverage = Mathf.SmoothStep(0.0f, SurveyWarmupS, clock - _firstObservation) * (1.0f - weather.Y);
        coverage *= 1.0f - Mathf.SmoothStep(AerialFadeStartM, MaximumEyeHeightM, eye.GlobalPosition.Y);
        DrawSegments(position, clock, weather.X, coverage, water);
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
            _field.Stamp(segment);
            SetInstance(count++, segment);
        }
        Multimesh.VisibleInstanceCount = count;
        water.SetShaderParameter(DomainParameter, _field.Publish(coverage));
        if (count > 0) SyncLip(water);
    }

    private void SetInstance(int index, CrestSegment segment)
    {
        var along = new Vector3(segment.Tangent.X, 0.0f, segment.Tangent.Y) * segment.HalfLength;
        var across = new Vector3(segment.Normal.X, 0.0f, segment.Normal.Y) * segment.Width;
        var root = new Vector3(segment.Center.X, 0.0f, segment.Center.Y);
        Multimesh.SetInstanceTransform(index, new Transform3D(new Basis(along, Vector3.Up, across), root));
        Multimesh.SetInstanceCustomData(index, new Color(segment.Strength, segment.Bend, segment.Seed, 0.0f));
    }

    private void SyncLip(ShaderMaterial water)
    {
        foreach (var parameter in LipLighting)
            _lip.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        foreach (StringName parameter in Spindrift.SurfaceInputs)
            _lip.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        foreach (StringName parameter in Spindrift.SurfaceTextures)
        {
            var resource = water.GetShaderParameter(parameter);
            if (_lip.GetShaderParameter(parameter).AsGodotObject() != resource.AsGodotObject())
                _lip.SetShaderParameter(parameter, resource);
        }
    }
}
