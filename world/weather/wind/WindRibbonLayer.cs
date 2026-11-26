using Godot;
using System;

internal sealed class WindRibbonLayer
{
    private const float CullingMarginMeters = 1;
    private static readonly StringName RibbonEye = "ribbon_eye";
    private static readonly StringName CameraBasis = "ribbon_camera_basis";
    private static readonly StringName ViewSlope = "ribbon_view_slope";
    public GpuParticles3D Particles { get; }
    public ShaderMaterial Motion { get; }
    private readonly ShaderMaterial _brush;
    private readonly float _far;

    public WindRibbonLayer(GpuParticles3D particles, float near, float far)
    {
        if (!(float.IsFinite(near) && float.IsFinite(far) && near >= 0 && far > near))
            throw new ArgumentOutOfRangeException(nameof(far), "The outer wind ribbon radius must exceed the inner radius.");
        Particles = particles;
        Motion = (ShaderMaterial)particles.ProcessMaterial;
        _brush = (ShaderMaterial)particles.MaterialOverride;
        _brush.SetShaderParameter("trail_history_seconds", particles.TrailLifetime);
        _brush.SetShaderParameter("ribbon_lifetime_seconds", particles.Lifetime);
        _far = far;
        SetShared("ribbon_range", new Vector2(near, far));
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
        SetShared("obstacle_heights", heights);
        SetShared("world_to_coast", worldToCoast);
        SetShared("inverse_map_span", inverseSpan);
        Motion.SetShaderParameter("ribbon_flow_heights", heights);
    }

    public void BindTower(Vector4 cylinder, float height)
    {
        Motion.SetShaderParameter("tower_base_radius", cylinder);
        Motion.SetShaderParameter("tower_height", height);
    }

    public void SetWindGrid(Vector2[] samples, Vector2 origin, float cell)
    {
        Motion.SetShaderParameter("ribbon_wind_grid", samples);
        Motion.SetShaderParameter("ribbon_wind_origin", origin);
        Motion.SetShaderParameter("ribbon_wind_cell", cell);
    }

    public void SetCamera(Transform3D lens, Vector2 slope)
    {
        bool relocated = Particles.GlobalPosition.DistanceTo(lens.Origin) > _far;
        Particles.GlobalPosition = lens.Origin;
        _brush.SetShaderParameter(RibbonEye, lens.Origin);
        Motion.SetShaderParameter(CameraBasis, lens.Basis);
        Motion.SetShaderParameter(ViewSlope, slope);
        if (relocated && Particles.Emitting && Particles.SpeedScale > 0) Particles.Restart();
    }

    private void SetShared(StringName parameter, Variant value)
    {
        Motion.SetShaderParameter(parameter, value);
        _brush.SetShaderParameter(parameter, value);
    }
}
