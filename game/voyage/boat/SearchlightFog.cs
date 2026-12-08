using Godot;
using System;

public partial class SearchlightFog : FogVolume
{
    // Confine the box cross-section to the visible inner scatter cone (~22.3 deg half-angle),
    // trimming ~29% of unused Froxel volume while preserving the full 65 m axial reach and soft fringe.
    private const float ScatterConeRatio = 0.84f;
    private const float FroxelMarginFraction = 0.05f;
    private static readonly StringName ScatterEnvironment = "scatter_environment";

    private ShaderMaterial _material;
    private Vector4 _environment = new(1f, 0f, 0f, 0f);
    private Vector4 _publishedEnvironment = new(-1f, -1f, -1f, -1f);
    private Vector3 _size;

    public override void _Ready()
    {
        var light = GetParent<SpotLight3D>();
        float reach = light.SpotRange;
        if (!float.IsFinite(reach) || reach <= 0f || light.SpotAngle is not (> 0f and < 90f))
            throw new InvalidOperationException("Searchlight fog requires a finite spotlight cone.");
        float diameter = 2f * reach * Mathf.Tan(Mathf.DegToRad(light.SpotAngle)) * ScatterConeRatio;
        Position = Vector3.Forward * (reach * 0.5f);
        Size = _size = new(diameter, diameter, reach);
        _material = Material as ShaderMaterial ?? throw new InvalidOperationException("Searchlight fog requires a scatter material.");
    }

    internal void ApplyEnvironment(float densityScale, float warmShift, float driftPhase) =>
        _environment = new(densityScale, warmShift, driftPhase, 0f);

    internal void PresentVisibility(Camera3D observer)
    {
        bool visible = _environment.X > 0f && (observer == null || IntersectsFroxels(observer));
        if (Visible != visible) Visible = visible;
        if (!visible || _environment.DistanceSquaredTo(_publishedEnvironment) < 1e-6f) return;
        _publishedEnvironment = _environment;
        _material.SetShaderParameter(ScatterEnvironment, _environment);
    }

    private bool IntersectsFroxels(Camera3D observer)
    {
        var world = observer.GetWorld3D();
        var environment = observer.Environment ?? world.Environment ?? world.FallbackEnvironment;
        if (environment?.VolumetricFogEnabled != true) return false;
        float length = environment.VolumetricFogLength;
        // Include the froxel reconstruction and temporal jitter around the visible frustum.
        float margin = MathF.Max(1f, length * FroxelMarginFraction);
        var view = observer.GetCameraTransform().AffineInverse() * GetGlobalTransformInterpolated();
        var halfDepth = view.Basis.Z * (_size.Z * 0.5f);
        var cone = new ViewCone(view.Origin + halfDepth, view.Origin - halfDepth,
            view.Basis.X * (_size.X * 0.5f), view.Basis.Y * (_size.Y * 0.5f));
        if (!cone.Overlaps(new(0f, 0f, -1f, 0f), margin) || !cone.Overlaps(new(0f, 0f, 1f, length), margin))
            return false;
        var p = observer.GetCameraProjection();
        var w = new Vector4(p.X.W, p.Y.W, p.Z.W, p.W.W);
        var x = new Vector4(p.X.X, p.Y.X, p.Z.X, p.W.X);
        var y = new Vector4(p.X.Y, p.Y.Y, p.Z.Y, p.W.Y);
        return cone.Overlaps(w + x, margin) && cone.Overlaps(w - x, margin)
            && cone.Overlaps(w + y, margin) && cone.Overlaps(w - y, margin);
    }

    private readonly record struct ViewCone(Vector3 Tip, Vector3 End, Vector3 RadiusX, Vector3 RadiusY)
    {
        internal bool Overlaps(Vector4 plane, float margin)
        {
            var normal = new Vector3(plane.X, plane.Y, plane.Z);
            float x = normal.Dot(RadiusX), y = normal.Dot(RadiusY);
            float support = MathF.Max(normal.Dot(Tip), normal.Dot(End) + MathF.Sqrt(x * x + y * y));
            return support + plane.W + margin * normal.Length() >= 0f;
        }
    }
}
