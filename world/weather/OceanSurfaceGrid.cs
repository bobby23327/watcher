using Godot;
using System;

internal readonly struct OceanSurfaceGrid
{
    internal const float MinimumCellMeters = 0.22f;
    internal const float MaximumInnerScale = 112f;
    internal const float ExtentMeters = 8234f;
    private const float CoreEnd = 0.25f, ShelfStart = 0.65f, HorizonStart = 0.76f;
    private const float ShelfSlope = 240f;
    private const float TargetEdgePixels = 8f;
    private readonly float _innerSlope, _acceleration, _shelfRadius, _horizonRadius, _tailCurve;
    internal float HalfIntervals { get; }
    internal float CellMeters { get; }
    internal float CoreRadius => _innerSlope * CoreEnd;

    internal OceanSurfaceGrid(float halfIntervals, float cellMeters)
    {
        if (!(halfIntervals > 0f && cellMeters > 0f && cellMeters * halfIntervals <= MaximumInnerScale + 0.001f))
            throw new ArgumentOutOfRangeException(nameof(cellMeters), "The near-water spacing must fit the shore grid.");
        HalfIntervals = halfIntervals;
        CellMeters = cellMeters;
        _innerSlope = halfIntervals * cellMeters;
        _acceleration = (ShelfSlope - _innerSlope) / (ShelfStart - CoreEnd);
        _shelfRadius = _innerSlope * CoreEnd + 0.5f * (_innerSlope + ShelfSlope) * (ShelfStart - CoreEnd);
        _horizonRadius = _shelfRadius + ShelfSlope * (HorizonStart - ShelfStart);
        // The rational outer map reaches the same horizon for every camera footprint and has an exact inverse.
        _tailCurve = (1f - Mathf.Sqrt(ShelfSlope * (1f - HorizonStart) / (ExtentMeters - _horizonRadius))) / (1f - HorizonStart);
    }

    internal static float ProjectedCellMeters(Camera3D camera, float heightAboveWater, float halfIntervals)
    {
        var viewport = camera.GetViewport();
        float pixels = viewport.GetVisibleRect().Size.Y * viewport.Scaling3DScale;
        // A newly attached viewport can still have no drawable pixels while water queries are already live.
        if (pixels <= 0f) return MinimumCellMeters;
        float depth = camera.Projection == Camera3D.ProjectionType.Orthogonal ? 1f : Mathf.Max(camera.Near, Mathf.Abs(heightAboveWater));
        float metersPerPixel = 2f * depth / (camera.GetCameraProjection().Y.Y * pixels);
        return Mathf.Clamp(TargetEdgePixels * metersPerPixel, MinimumCellMeters, MaximumInnerScale / halfIntervals);
    }

    internal float Radius(float u)
    {
        if (u <= CoreEnd) return _innerSlope * u;
        if (u < ShelfStart)
        {
            float v = u - CoreEnd;
            return CoreRadius + v * (_innerSlope + 0.5f * _acceleration * v);
        }
        if (u <= HorizonStart) return _shelfRadius + ShelfSlope * (u - ShelfStart);
        if (u >= 1f) return ExtentMeters;
        float tail = u - HorizonStart, scale = 1f - _tailCurve * tail;
        return _horizonRadius + ShelfSlope * tail / (scale * scale);
    }

    internal float Parameter(float r)
    {
        if (r <= CoreRadius) return r / _innerSlope;
        if (r < _shelfRadius)
        {
            float distance = r - CoreRadius;
            return CoreEnd + 2f * distance / (_innerSlope + Mathf.Sqrt(_innerSlope * _innerSlope + 2f * _acceleration * distance));
        }
        if (r <= _horizonRadius) return ShelfStart + (r - _shelfRadius) / ShelfSlope;
        if (r >= ExtentMeters) return 1f;
        float tail = (r - _horizonRadius) / ShelfSlope;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return HorizonStart + 4f * tail / ((1f + root) * (1f + root));
    }

    internal float SpanAtRadius(float r)
    {
        if (r <= CoreRadius) return CellMeters;
        if (r < _shelfRadius) return Mathf.Sqrt(_innerSlope * _innerSlope + 2f * _acceleration * (r - CoreRadius)) / HalfIntervals;
        if (r <= _horizonRadius) return ShelfSlope / HalfIntervals;
        float tail = (Mathf.Min(r, ExtentMeters) - _horizonRadius) / ShelfSlope;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return 0.25f * ShelfSlope * root * (1f + root) * (1f + root) / HalfIntervals;
    }
}
