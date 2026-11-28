using Godot;
using System;

internal delegate void RenderedWaterDepthSampler(ReadOnlySpan<Vector3> points, Span<float> depths);

public partial class Ocean
{
    private const float SurfaceEdgeTolerance = -0.00001f;
    private const int AdjacentSurfaceWalkSteps = 2;
    private const float GridExtentMeters = InnerGridScale + ShelfGridScale + HorizonGridScale;
    private Vector2I? _playerSurfaceCell;
    private SurfaceTriangle _playerSurfaceTriangle;
    private ulong _playerSurfaceVersion;

    private readonly record struct SurfaceTriangle(Vector3 Corner, Vector3 Left, Vector3 Right)
    {
        internal Vector3 Weights(Vector2 point)
        {
            Vector2 a = Xz(Left - Corner), b = Xz(Right - Corner), p = point - Xz(Corner);
            float determinant = a.Cross(b);
            if (Mathf.IsZeroApprox(determinant)) throw new InvalidOperationException("Degenerate ocean grid triangle.");
            float u = p.Cross(b) / determinant;
            float v = a.Cross(p) / determinant;
            return new(1f - u - v, u, v);
        }

        internal float InterpolateHeight(Vector3 weights) => weights.Dot(new(Corner.Y, Left.Y, Right.Y));
    }

    internal void SampleRenderedDepths(ReadOnlySpan<Vector3> points, Span<float> depths)
    {
        if (depths.Length != points.Length) throw new ArgumentException("Water depth samples require matching spans.", nameof(depths));
        RefreshFrame();
        Vector2I? cell = null;
        SurfaceTriangle triangle = default;
        for (int index = 0; index < points.Length; index++)
        {
            Vector3 point = points[index];
            if (!point.IsFinite()) throw new ArgumentException("Water depth sample points must be finite.", nameof(points));
            Vector2 local = TransformToCoastXZ(Xz(point));
            float level = _pools.TryGetIsolatedLevel(local, out float isolated)
                ? isolated : CachedTriangleHeight(local, ref cell, ref triangle);
            depths[index] = _pose.Origin.Y + level - point.Y;
        }
    }

    internal float SamplePlayerSurfaceHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        ulong version = ShoreQueryVersion;
        Vector2 local = TransformToCoastXZ(worldXz);
        if (_pools.TryGetIsolatedLevel(local, out float level)) return _pose.Origin.Y + level;
        var offset = (local - _voyageGridCenter).Abs();
        // A teleport can query the destination before the camera's ocean mesh has moved there.
        if (Mathf.Max(offset.X, offset.Y) > GridExtentMeters) return ResolveShorePoint(local).Height;
        float height = CachedTriangleHeight(local, ref _playerSurfaceCell, ref _playerSurfaceTriangle,
            triangleCurrent: version == _playerSurfaceVersion);
        _playerSurfaceVersion = version;
        return _pose.Origin.Y + height;
    }

    private float CachedTriangleHeight(Vector2 point, ref Vector2I? cell, ref SurfaceTriangle triangle, bool triangleCurrent = true)
    {
        // Nearby queries often share a displaced triangle along a rail or a near plane.
        if (cell is Vector2I previous)
        {
            if (triangleCurrent)
            {
                Vector3 weights = triangle.Weights(point);
                if (weights.X >= SurfaceEdgeTolerance && weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance)
                    return triangle.InterpolateHeight(weights);
            }
            // Across wave updates only the cell is a search hint. Its three vertices must be rebuilt.
            if (TryLocateSurfaceTriangle(point, ref previous, AdjacentSurfaceWalkSteps, out var adjacent, out var adjacentWeights)
                && adjacentWeights.X >= SurfaceEdgeTolerance)
            {
                cell = previous;
                triangle = adjacent;
                return adjacent.InterpolateHeight(adjacentWeights);
            }
        }
        // A batch can jump across the hull or past a fold. Seed the full walk from this point's displacement.
        var search = SurfaceCellAt(point);
        triangle = LocateSurfaceTriangle(point, ref search, out var resolvedWeights);
        cell = search;
        return triangle.InterpolateHeight(resolvedWeights);
    }

}
