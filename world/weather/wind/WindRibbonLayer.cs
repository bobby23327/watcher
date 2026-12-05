using Godot;
using System;

internal sealed class WindRibbonLayer
{
    private static readonly StringName InverseMapSpanUniform = "inverse_map_span";
    private static readonly StringName ObstacleHeightsUniform = "obstacle_heights";
    private static readonly StringName RibbonFlowHeightsUniform = "ribbon_flow_heights";
    private static readonly StringName RibbonLifetimeSecondsUniform = "ribbon_lifetime_seconds";
    private static readonly StringName RibbonRangeUniform = "ribbon_range";
    private static readonly StringName RibbonWindCellUniform = "ribbon_wind_cell";
    private static readonly StringName RibbonWindGridUniform = "ribbon_wind_grid";
    private static readonly StringName RibbonWindOriginUniform = "ribbon_wind_origin";
    private static readonly StringName TowerBaseRadiusUniform = "tower_base_radius";
    private static readonly StringName TowerHeightUniform = "tower_height";
    private static readonly StringName TrailHistorySecondsUniform = "trail_history_seconds";
    private static readonly StringName WorldToCoastUniform = "world_to_coast";

    private const float CullingMarginMeters = 1;
    private static readonly StringName RibbonEye = "ribbon_eye";
    private static readonly StringName CameraBasis = "ribbon_camera_basis";
    private static readonly StringName ViewSlope = "ribbon_view_slope";
    public GpuParticles3D Particles { get; }
    public ShaderMaterial Motion { get; }
    private readonly ShaderMaterial _brush;
    private readonly float _far;
    private Vector2? _windGridOrigin;
    private float _windGridCell;
    private (Transform3D Lens, Vector2 Slope)? _lastCamera;

    public WindRibbonLayer(GpuParticles3D particles, float near, float far)
    {
        if (!(float.IsFinite(near) && float.IsFinite(far) && near >= 0 && far > near))
            throw new ArgumentOutOfRangeException(nameof(far), "The outer wind ribbon radius must exceed the inner radius.");
        Particles = particles;
        Motion = (ShaderMaterial)particles.ProcessMaterial;
        _brush = (ShaderMaterial)particles.MaterialOverride;
        _brush.SetShaderParameter(TrailHistorySecondsUniform, particles.TrailLifetime);
        _brush.SetShaderParameter(RibbonLifetimeSecondsUniform, particles.Lifetime);
        _far = far;
        SetShared(RibbonRangeUniform, new Vector2(near, far));
        var extent = Vector3.One * (far + CullingMarginMeters);
        particles.VisibilityAabb = new Aabb(-extent, extent * 2);
        var layout = particles.DrawPass1 as RibbonTrailMesh
            ?? throw new InvalidOperationException($"{particles.Name} needs a ribbon trail layout.");
        var (geometry, bindings) = WindTrailMesh.Build(layout.Sections, layout.SectionSegments);
        particles.DrawPass1 = geometry;
        particles.DrawSkin = bindings;
    }

    public void BindClearance(Texture2D heights, Transform3D worldToCoast, float inverseSpan)
    {
        SetShared(ObstacleHeightsUniform, heights);
        SetShared(WorldToCoastUniform, worldToCoast);
        SetShared(InverseMapSpanUniform, inverseSpan);
        Motion.SetShaderParameter(RibbonFlowHeightsUniform, heights);
    }

    public void BindTower(Vector4 cylinder, float height)
    {
        Motion.SetShaderParameter(TowerBaseRadiusUniform, cylinder);
        Motion.SetShaderParameter(TowerHeightUniform, height);
    }

    public void SetWindGrid(Vector2[] samples, Vector2 origin, float cell)
        => SetWindGrid(samples, origin, cell, samplesChanged: true);

    internal void SetWindGrid(Vector2[] samples, Vector2 origin, float cell, bool samplesChanged)
    {
        if (samplesChanged) Motion.SetShaderParameter(RibbonWindGridUniform, samples);
        if (_windGridOrigin != origin) Motion.SetShaderParameter(RibbonWindOriginUniform, origin);
        if (!_windGridOrigin.HasValue || _windGridCell != cell) Motion.SetShaderParameter(RibbonWindCellUniform, cell);
        (_windGridOrigin, _windGridCell) = (origin, cell);
    }

    internal void DisableWindGrid()
    {
        if (!_windGridOrigin.HasValue) return;
        _windGridOrigin = null;
        Motion.SetShaderParameter(RibbonWindCellUniform, 0f);
    }

    public void SetCamera(Transform3D lens, Vector2 slope)
    {
        bool relocated = Particles.GlobalPosition.DistanceTo(lens.Origin) > _far;
        if (_lastCamera?.Lens.Origin != lens.Origin)
        {
            Particles.GlobalPosition = lens.Origin;
            _brush.SetShaderParameter(RibbonEye, lens.Origin);
        }
        if (_lastCamera?.Lens.Basis != lens.Basis) Motion.SetShaderParameter(CameraBasis, lens.Basis);
        if (_lastCamera?.Slope != slope) Motion.SetShaderParameter(ViewSlope, slope);
        _lastCamera = (lens, slope);
        if (relocated && Particles.Emitting && Particles.SpeedScale > 0) Particles.Restart();
    }

    private void SetShared(StringName parameter, Variant value)
    {
        Motion.SetShaderParameter(parameter, value);
        _brush.SetShaderParameter(parameter, value);
    }
}
