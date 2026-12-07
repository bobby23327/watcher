using Godot;
using System;

internal delegate void RenderedWaterDepthSampler(ReadOnlySpan<Vector3> points, Span<float> depths);

public partial class Ocean
{
    private const float SurfaceEdgeTolerance = -0.00001f;
    private const int AdjacentSurfaceWalkSteps = 2;
    private const int SurfaceTriangleWalkSteps = 28;
    private static readonly StringName TileBlendParameter = "ocean_tile_blend";
    private readonly OceanTileLayout _tileLayout = new();
    private OceanTileBatch _tileBatch;
    private Vector2 _tileDisplacementBound;
    private OceanTileLayout.Cell? _playerSurfaceCell;
    private SurfaceTriangle _playerSurfaceTriangle;
    private ulong _playerSurfaceVersion;
    private const int SurfaceVertexCacheSize = 64;
    private readonly record struct SurfaceVertex(OceanTileLayout.Cell Cell, ulong Version, Vector3 Position);
    private readonly SurfaceVertex[] _surfaceVertices = new SurfaceVertex[SurfaceVertexCacheSize];
    internal OceanTileLayout SurfaceTiles => _tileLayout;

    private void InitializeSurfaceTiles()
    {
        WaterParameters.Set(TileBlendParameter, OceanTileLayout.MorphRanges());
        _baseCullingBounds = CustomAabb;
        _tileBatch = new OceanTileBatch();
        _tileLayout.Update(_surfaceGridCenter);
        _tileBatch.Publish(_tileLayout);
        UpdateTileBounds(_baseCullingBounds.Value);
        Multimesh = _tileBatch.Mesh;
    }

    private void UpdateTileBounds(Aabb authored)
    {
        var coverage = _tileLayout.Coverage;
        var start = OceanTileLayout.Position(coverage.Position) - Vector2.One * _tileDisplacementBound.Y;
        var size = OceanTileLayout.Position(coverage.Size) + Vector2.One * (2f * _tileDisplacementBound.Y);
        var bounds = new Aabb(new(start.X, authored.Position.Y - _tileDisplacementBound.X, start.Y),
            new(size.X, authored.Size.Y + 2f * _tileDisplacementBound.X, size.Y));
        if (CustomAabb != bounds) CustomAabb = bounds;
    }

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
        ulong version = ShoreQueryVersion;
        OceanTileLayout.Cell? cell = null;
        SurfaceTriangle triangle = default;
        for (int index = 0; index < points.Length; index++)
        {
            Vector3 point = points[index];
            if (!point.IsFinite()) throw new ArgumentException("Water depth sample points must be finite.", nameof(points));
            depths[index] = SampleVisibleSurfaceHeight(TransformToCoastXZ(Xz(point)), version, ref cell, ref triangle) - point.Y;
        }
    }

    internal float SamplePlayerSurfaceHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        return SamplePlayerSurfaceHeight(worldXz, ShoreQueryVersion);
    }

    private float SamplePlayerSurfaceHeight(Vector2 worldXz, ulong version)
    {
        float height = SampleVisibleSurfaceHeight(TransformToCoastXZ(worldXz), version, ref _playerSurfaceCell, ref _playerSurfaceTriangle,
            triangleCurrent: version == _playerSurfaceVersion);
        _playerSurfaceVersion = version;
        return height;
    }

    private float SampleVisibleSurfaceHeight(Vector2 local, ulong version, ref OceanTileLayout.Cell? cell,
        ref SurfaceTriangle triangle, bool triangleCurrent = true)
    {
        if (_pools.TryGetIsolatedLevel(local, out float level))
        {
            cell = null;
            return _pose.Origin.Y + level;
        }
        // A teleport can query the destination before the camera's ocean mesh has moved there.
        bool outside = OutsideSurfaceGrid(local);
        if (outside) cell = null;
        float oceanHeight = outside ? ResolveShorePoint(local).Height - _pose.Origin.Y
            : CachedTriangleHeight(local, version, ref cell, ref triangle, triangleCurrent);
        return _pose.Origin.Y + _pools.ResolveConnectedLevel(local, TideLevel, oceanHeight);
    }

    private bool OutsideSurfaceGrid(Vector2 local) => !_tileLayout.Contains(local);

    private float CachedTriangleHeight(Vector2 point, ulong version, ref OceanTileLayout.Cell? cell, ref SurfaceTriangle triangle, bool triangleCurrent = true)
    {
        // Nearby queries often share a displaced triangle along a rail or a near plane.
        if (cell is OceanTileLayout.Cell previous)
        {
            if (triangleCurrent)
            {
                Vector3 weights = triangle.Weights(point);
                if (weights.X >= SurfaceEdgeTolerance && weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance)
                    return triangle.InterpolateHeight(weights);
            }
            // Across wave updates only the cell is a search hint. Its three vertices must be rebuilt.
            var source = OceanTileLayout.Position(previous.Index);
            if (_tileLayout.TryGetCell(source + Vector2.One * (OceanTileLayout.Pitch(previous.Level) * 0.5f), out var active)
                && active == previous && TryLocateSurfaceTriangle(point, ref previous, AdjacentSurfaceWalkSteps, version, out var adjacent, out var adjacentWeights))
            {
                cell = previous;
                triangle = adjacent;
                return adjacent.InterpolateHeight(adjacentWeights);
            }
        }
        triangle = LocateSurfaceTriangle(point, version, out var search, out var resolvedWeights);
        cell = search;
        return triangle.InterpolateHeight(resolvedWeights);
    }

    private SurfaceTriangle LocateSurfaceTriangle(Vector2 local, ulong version, out OceanTileLayout.Cell cell, out Vector3 weights)
    {
        if (_tileLayout.TryGetCell(local, out cell) &&
            TryLocateSurfaceTriangle(local, ref cell, SurfaceTriangleWalkSteps, version, out var triangle, out weights)) return triangle;
        throw new InvalidOperationException($"Cannot locate an ocean tile triangle at {local}.");
    }

    private bool TryLocateSurfaceTriangle(Vector2 point, ref OceanTileLayout.Cell cell, int stepLimit, ulong version,
        out SurfaceTriangle triangle, out Vector3 weights)
    {
        triangle = default;
        weights = default;
        for (int step = 0; step < stepLimit; step++)
        {
            Vector3 left = CachedTileVertex(cell.At(Vector2I.Down), version);
            Vector3 right = CachedTileVertex(cell.At(Vector2I.Right), version);
            bool lower = Xz(right - left).Cross(point - Xz(left)) <= 0f;
            triangle = new(CachedTileVertex(lower ? cell : cell.At(Vector2I.One), version), left, right);
            weights = triangle.Weights(point);
            if (weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance) return true;
            Vector2I direction = lower ? (weights.Y < weights.Z ? Vector2I.Up : Vector2I.Left)
                : (weights.Y < weights.Z ? Vector2I.Right : Vector2I.Down);
            if (!_tileLayout.TryStep(cell, direction, point, out cell)) return false;
        }
        return false;
    }

    private Vector3 CachedTileVertex(OceanTileLayout.Cell cell, ulong version)
    {
        int pitch = 1 << cell.Level;
        int column = cell.Index.X / pitch, row = cell.Index.Y / pitch;
        int slot = (column + 19 * row + 11 * cell.Level) & (SurfaceVertexCacheSize - 1);
        ref var cached = ref _surfaceVertices[slot];
        if (cached.Version == version && cached.Cell == cell) return cached.Position;
        var position = TileVertex(cell);
        cached = new(cell, version, position);
        return position;
    }

    internal Vector3 TileVertex(OceanTileLayout.Cell vertex)
    {
        var source = OceanTileLayout.Position(vertex.Index);
        float weight = _tileLayout.MorphWeight(source, vertex.Level);
        if (weight <= 0f) return TileSample(source, vertex.Level);
        var (first, second) = OceanTileLayout.ParentSamples(vertex);
        var coarse = TileSample(OceanTileLayout.Position(first), vertex.Level + 1);
        if (first != second)
            coarse = (coarse + TileSample(OceanTileLayout.Position(second), vertex.Level + 1)) * 0.5f;
        return weight >= 1f ? coarse : TileSample(source, vertex.Level).Lerp(coarse, weight);
    }

    private Vector3 TileSample(Vector2 source, int level)
    {
        float pitch = OceanTileLayout.Pitch(level);
        float attenuation = _pools.Attenuation(source);
        var wave = UnrestrictedSurfaceDisplacement(source, pitch, attenuation, out _);
        // Parent samples stay inside the child's horizontal orbit budget during the blend.
        var orbit = OceanSurfaceGrid.LimitUniformOrbit(wave.Bands, Mathf.Max(OceanTileLayout.BasePitch, pitch * 0.5f), wave.OpenWater);
        var displaced = source + orbit;
        return new(displaced.X, AttenuatedParcelHeight(displaced, wave.Y, attenuation), displaced.Y);
    }
}
