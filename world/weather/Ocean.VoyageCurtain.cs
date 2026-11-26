using Godot;
using System;
using System.Collections.Generic;

public partial class Ocean
{
    private static readonly StringName CurtainTransformParameter = "launch_curtain_from_world";
    private static readonly StringName CurtainFootprintParameter = "launch_curtain_footprint";

    private readonly record struct SurfaceTriangle(Vector3 Corner, Vector3 Left, Vector3 Right)
    {
        internal Vector3 Weights(Vector2 point)
        {
            Vector2 a = Xz(Left - Corner), b = Xz(Right - Corner), p = point - Xz(Corner);
            float determinant = a.Cross(b);
            if (Mathf.IsZeroApprox(determinant)) throw new InvalidOperationException("Degenerate ocean grid triangle.");
            float u = p.Cross(b) / determinant, v = a.Cross(p) / determinant;
            return new(1f - u - v, u, v);
        }

        internal float Height(Vector2 point) => Weights(point).Dot(new(Corner.Y, Left.Y, Right.Y));

        internal float Exit(Vector2 from, Vector2 to)
        {
            Vector3 start = Weights(from), end = Weights(to);
            float exit = 1f;
            for (int axis = 0; axis < 3; axis++)
            {
                if (end[axis] >= 0f || start[axis] <= end[axis]) continue;
                exit = Mathf.Min(exit, Mathf.Max(0f, start[axis]) / (start[axis] - end[axis]));
            }
            return exit;
        }
    }

    internal void TraceVoyageSurface(Vector3 worldFrom, Vector3 worldTo, List<Vector3> profile)
    {
        const float EdgeStepMeters = 0.001f;
        const int MaximumCrossings = 80;
        Vector2 from = ToCoastXZ(Xz(worldFrom)), to = TransformToCoastXZ(Xz(worldTo));
        float step = EdgeStepMeters / from.DistanceTo(to);
        float progress = 0f;
        // The next crossing starts in or next to the previous displaced grid cell.
        var cell = SurfaceCellAt(from);
        for (int crossing = 0; crossing < MaximumCrossings; crossing++)
        {
            float inside = Mathf.Min(1f, progress + step);
            Vector2 current = from.Lerp(to, inside);
            var triangle = LocateSurfaceTriangle(current, ref cell);
            if (crossing == 0) profile.Add(SurfacePoint(from, triangle));
            float next = Mathf.Lerp(inside, 1f, triangle.Exit(current, to));
            profile.Add(SurfacePoint(from.Lerp(to, next), triangle));
            if (next >= 1f) return;
            progress = next;
        }
        throw new InvalidOperationException("The launch curtain exceeded the sea grid crossing budget.");
    }

    private Vector3 SurfacePoint(Vector2 xz, SurfaceTriangle triangle) =>
        _pose * new Vector3(xz.X, triangle.Height(xz), xz.Y);

    internal void SetVoyageCurtain(Projection fromWorld, Vector3 footprint)
    {
        foreach (var layer in _hullWaterLayers)
        {
            layer.SetShaderParameter(CurtainTransformParameter, fromWorld);
            layer.SetShaderParameter(CurtainFootprintParameter, footprint);
        }
    }
}
