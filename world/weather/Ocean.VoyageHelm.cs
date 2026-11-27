using Godot;
using System;

public partial class Ocean
{
    internal void SampleHelmPlaneDepths(ReadOnlySpan<Vector3> points, Span<float> depths)
    {
        if (depths.Length != points.Length) throw new ArgumentException("Helm samples require matching spans.", nameof(depths));
        RefreshFrame();
        Vector2I? cell = null;
        SurfaceTriangle triangle = default;
        for (int index = 0; index < points.Length; index++)
        {
            Vector3 point = points[index];
            if (!point.IsFinite()) throw new ArgumentException("Helm plane points must be finite.", nameof(points));
            Vector2 local = TransformToCoastXZ(Xz(point));
            float level = _pools.TryGetIsolatedLevel(local, out float isolated)
                ? isolated : HelmPlaneTriangleHeight(local, ref cell, ref triangle);
            depths[index] = _pose.Origin.Y + level - point.Y;
        }
    }

    private float HelmPlaneTriangleHeight(Vector2 point, ref Vector2I? cell, ref SurfaceTriangle triangle)
    {
        // Most of the near plane fits in one displaced triangle at the gameplay near clip.
        if (cell.HasValue)
        {
            const float EdgeTolerance = -0.00001f;
            Vector3 weights = triangle.Weights(point);
            if (weights.X >= EdgeTolerance && weights.Y >= EdgeTolerance && weights.Z >= EdgeTolerance)
                return triangle.Height(point);
        }
        var search = cell ?? SurfaceCellAt(point);
        triangle = LocateSurfaceTriangle(point, ref search);
        cell = search;
        return triangle.Height(point);
    }

    internal void PublishHelmCurtainLight(ShaderMaterial curtain)
    {
        CopyHelmLight(curtain, SurfaceUniform.SkyFill);
        CopyHelmLight(curtain, SurfaceUniform.DirectionToSun);
        CopyHelmLight(curtain, SurfaceUniform.SunIrradiance);
        curtain.SetShaderParameter("squall", _weatherBlend.X);
    }

    private void CopyHelmLight(ShaderMaterial curtain, StringName parameter)
    {
        using var value = _water.GetShaderParameter(parameter);
        if (value.VariantType != Variant.Type.Nil) curtain.SetShaderParameter(parameter, value);
    }
}
