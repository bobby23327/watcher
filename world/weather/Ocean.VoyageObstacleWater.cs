using Godot;
using System;

public partial class Ocean
{
    private const float MaximumReflectionMeters = 0.48f;
    private const float ReflectionRmsGain = 0.48f;
    private const float ReflectionFadeStart = 1.2f;
    private const float ReflectionFadeEnd = 2.8f;
    private static readonly StringName ObstacleAtlas = "voyage_obstacle_atlas";
    private static readonly StringName ObstacleWindow = "voyage_obstacle_window";
    private static readonly StringName ObstacleCoverage = "voyage_obstacle_coverage";
    private static readonly StringName ObstacleWaveActive = "voyage_obstacle_wave_active";
    private static readonly StringName ObstacleAxes = "voyage_obstacle_chart_axes";
    private static readonly StringName ObstacleOffset = "voyage_obstacle_chart_offset";
    private static readonly StringName ObstacleReturnPrimary = "voyage_obstacle_return_primary";
    private static readonly StringName ObstacleReturnSecondary = "voyage_obstacle_return_secondary";
    private static readonly StringName StructureSections = "voyage_structure_sections";
    private static readonly StringName StructureSectionDomain = "voyage_structure_section_domain";
    private static readonly StringName StructureSectionPose = "voyage_structure_section_pose";
    private VoyageObstacleWaterField _voyageObstacleWater;
    private VoyageObstacle? _structureContact;
    private Vector4 _obstacleChartAxes;
    private Vector3 _obstacleChartOffset;
    private Vector4 _obstacleReturnPrimary, _obstacleReturnSecondary;

    internal void ConfigureVoyageObstacleWater(VoyageObstacle[] obstacles, Func<VoyageObstacle, Vector2, float> reefBedElevation,
        VoyageObstacleWaterUpdates updates = VoyageObstacleWaterUpdates.Immediate, VoyageWaterline[] shores = null)
    {
        RequireVoyage();
        ArgumentNullException.ThrowIfNull(obstacles);
        if (obstacles.Length > 0) ArgumentNullException.ThrowIfNull(reefBedElevation);
        ClearVoyageObstacleWater();
        if (obstacles.Length == 0 && (shores == null || shores.Length == 0)) return;
        RefreshFrame();
        _voyageObstacleWater = new VoyageObstacleWaterField(obstacles, reefBedElevation, updates, shores);
        RefreshVoyageObstacleFrame();
        UpdateVoyageObstacleWater();
    }

    private void ClearVoyageObstacleWater()
    {
        if (_voyageObstacleWater == null) return;
        var field = _voyageObstacleWater;
        _voyageObstacleWater = null;
        SetVoyageStructureContact(null);
        PublishVoyageObstacleWater();
        field.Dispose();
    }

    internal VoyageStructureWaterline VoyageStructureSection(VoyageObstacle obstacle) =>
        (VoyageStructureWaterline)VoyageStructureWaterlineAt(obstacle).Section;

    internal VoyageWaterline VoyageStructureWaterlineAt(VoyageObstacle obstacle) =>
        (_voyageObstacleWater ?? throw new InvalidOperationException("Voyage obstacle water must be configured.")).StructureWaterline(obstacle);

    internal void SetVoyageStructureContact(VoyageObstacle? obstacle)
    {
        if (_structureContact == obstacle) return;
        if (RenderingServer.GetRenderingDevice() == null) return;
        if (obstacle is not { } structure)
        {
            _water.SetShaderParameter(StructureSectionDomain, Vector4.Zero);
            _water.SetShaderParameter(StructureSections, default(Variant));
            _structureContact = null;
            return;
        }
        var section = VoyageStructureSection(structure);
        Rect2 bounds = section.Bounds;
        _water.SetShaderParameter(StructureSections, section.Texture);
        _water.SetShaderParameter(StructureSectionDomain, new Vector4(bounds.Position.X, bounds.Position.Y, 1f / bounds.Size.X, 1f / bounds.Size.Y));
        _water.SetShaderParameter(StructureSectionPose, new Vector4(structure.Center.X, structure.Center.Y, Mathf.Cos(structure.Yaw), Mathf.Sin(structure.Yaw)));
        _structureContact = structure;
    }

    private void RefreshVoyageObstacleFrame()
    {
        if (_voyageObstacleWater == null) return;
        Vector3 east = _pose.Basis.X, south = _pose.Basis.Z;
        Vector2 offset = Xz(_pose.Origin) + _voyageOrigin;
        var axes = new Vector4(east.X, south.X, east.Z, south.Z);
        var origin = new Vector3(offset.X, offset.Y, _pose.Origin.Y);
        if (axes == _obstacleChartAxes && origin == _obstacleChartOffset) return;
        _obstacleChartAxes = axes;
        _obstacleChartOffset = origin;
        if (_voyageObstacleWater.HasCoverage) PublishVoyageObstacleWater();
    }

    private void UpdateVoyageObstacleWater()
    {
        if (_voyageObstacleWater == null) return;
        var swell = _worldSwell ?? OffshoreSwellState.Fair.BlendTo(OffshoreSwellState.Storm, _weatherBlend.X);
        var forcing = VoyageObstacleWaterForcing.From(swell, TideLevel + _pose.Origin.Y);
        bool changed = _voyageObstacleWater.Update(VoyageObstacleChartPoint(_surfaceGridCenter), forcing);
        if (!_voyageObstacleWater.HasCoverage && !changed) return;
        float strength = _voyageObstacleWater.HasWaveCoverage
            ? Mathf.Min(MaximumReflectionMeters, swell.RmsMeters * ReflectionRmsGain) * (1f - _weatherBlend.Y) : 0f;
        var primary = ReflectionCarrier(swell.Primary, strength * forcing.PrimaryEnergy);
        var secondary = ReflectionCarrier(swell.Secondary, strength * (1f - forcing.PrimaryEnergy));
        if (!changed && _obstacleReturnPrimary == primary && _obstacleReturnSecondary == secondary) return;
        _obstacleReturnPrimary = primary;
        _obstacleReturnSecondary = secondary;
        PublishVoyageObstacleWater();
    }

    private static Vector4 ReflectionCarrier(SwellSource swell, float amplitude)
    {
        if (amplitude <= 0f) return Vector4.Zero;
        Vector2 waveNumber = -swell.Heading * (Mathf.Tau / swell.PeakLengthMeters);
        return new(waveNumber.X, waveNumber.Y, -Mathf.Tau / swell.PeakPeriodSeconds, amplitude);
    }

    private void PublishVoyageObstacleWater()
    {
        _shoreQueryVersion++;
        foreach (var material in _hillMaterials)
            if (IsInstanceValid(material)) BindVoyageObstacleWater(material);
    }

    private void BindVoyageObstacleWater(ShaderMaterial material)
    {
        var field = _voyageObstacleWater;
        material.SetShaderParameter(ObstacleCoverage, field?.Coverage ?? Vector4.Zero);
        material.SetShaderParameter(ObstacleWaveActive, field?.HasWaveCoverage == true);
        material.SetShaderParameter(ObstacleAtlas, field?.Texture is { } texture ? texture : default(Variant));
        if (field is not { HasCoverage: true }) return;
        material.SetShaderParameter(ObstacleWindow, field.Window);
        material.SetShaderParameter(ObstacleAxes, _obstacleChartAxes);
        material.SetShaderParameter(ObstacleOffset, _obstacleChartOffset);
        material.SetShaderParameter(ObstacleReturnPrimary, _obstacleReturnPrimary);
        material.SetShaderParameter(ObstacleReturnSecondary, _obstacleReturnSecondary);
    }

    private Vector2 VoyageObstacleChartPoint(Vector2 coast) => new(
        _obstacleChartOffset.X + _obstacleChartAxes.X * coast.X + _obstacleChartAxes.Y * coast.Y,
        _obstacleChartOffset.Y + _obstacleChartAxes.Z * coast.X + _obstacleChartAxes.W * coast.Y);

    private Vector2 VoyageObstacleMotionAt(Vector2 coast, out Vector2 chart)
    {
        chart = Vector2.Zero;
        if (_voyageObstacleWater is not { HasWaveCoverage: true } field) return Vector2.Zero;
        chart = VoyageObstacleChartPoint(coast);
        return field.SampleMotion(chart);
    }

    private float VoyageWaveTransmissionAt(Vector2 coast) => 1f - VoyageObstacleMotionAt(coast, out _).X;

    internal bool HasVoyageWaveShelterAt(Vector2 coast) => VoyageObstacleMotionAt(coast, out _) != Vector2.Zero;

    internal float VoyageSolidCoverageAt(Vector2 coast) => _voyageObstacleWater is { HasCoverage: true } field
        ? Mathf.Max(0f, -field.Sample(VoyageObstacleChartPoint(coast)).Z) : 0f;

    private float VoyageReflectedHeight(Vector2 chart, float span, float envelope) => envelope > 0f
        ? envelope * (ReflectedHeight(_obstacleReturnPrimary, chart, span) + ReflectedHeight(_obstacleReturnSecondary, chart, span)) : 0f;

    private float ReflectedHeight(Vector4 carrier, Vector2 chart, float span)
    {
        if (carrier.W <= 0f) return 0f;
        var waveNumber = new Vector2(carrier.X, carrier.Y);
        float fade = 1f - Mathf.SmoothStep(ReflectionFadeStart, ReflectionFadeEnd, span * waveNumber.Length());
        return carrier.W * fade * Mathf.Sin(waveNumber.Dot(chart) + carrier.Z * WaveClock);
    }

    private float VoyageReefBed(Vector2 coast)
    {
        if (_voyageObstacleWater is not { HasCoverage: true } field) return float.NegativeInfinity;
        float encoded = field.Sample(VoyageObstacleChartPoint(coast)).Z;
        return VoyageObstacleWaterGeometry.ReefElevation(encoded) - _pose.Origin.Y;
    }
}
