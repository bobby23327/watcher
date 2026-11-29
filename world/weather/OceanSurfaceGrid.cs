using Godot;
using System;

internal readonly struct OceanSurfaceGrid
{
    internal const float MinimumCellMeters = 0.22f;
    internal const float MaximumInnerScale = 112f;
    internal const float ExtentMeters = 8234f;
    internal const int VoyageSubdivisions = 254, HillSubdivisions = 334;
    internal const float VoyageHalfIntervals = (VoyageSubdivisions + 1) * 0.5f;
    private const float CoreEnd = 0.25f, ShelfStart = 0.65f, HorizonStart = 0.76f;
    private const float ShelfSlope = 240f;
    private const float HillRampIntervals = 16f, HillHorizonIntervals = 9f, HillCellMeters = 22f;
    private const float TargetEdgePixels = 8f;
    // In triangle edge units each column changes by less than twice this budget. Below one,
    // the straight path from the original to the displaced triangle cannot cross zero determinant.
    private const float OrbitEdgeBudget = 0.45f, OrbitEdgeKnee = 0.30f;
    private const float OrbitLoadSmoothing = 0.01f;
    private readonly float _coreEnd, _shelfStart, _hillStart, _horizonStart;
    private readonly float _shelfStep, _hillStep, _nearGrowth, _hillGrowth;
    private readonly float _shelfRadius, _hillRadius, _horizonRadius, _tailCurve;
    internal float HalfIntervals { get; }
    internal float CellMeters { get; }
    internal bool HillRings { get; }
    internal float CoreRadius => CellMeters * _coreEnd;

    internal OceanSurfaceGrid(float halfIntervals, float cellMeters, bool hillRings = false)
    {
        float nearIntervals = hillRings ? VoyageHalfIntervals : halfIntervals;
        if (hillRings && halfIntervals != (HillSubdivisions + 1) * 0.5f)
            throw new ArgumentOutOfRangeException(nameof(halfIntervals), "The hill rings need the voyage hill mesh.");
        if (!(nearIntervals > 0f && cellMeters > 0f && cellMeters * nearIntervals <= MaximumInnerScale + 0.001f))
            throw new ArgumentOutOfRangeException(nameof(cellMeters), "The near-water spacing must fit the shore grid.");
        HalfIntervals = halfIntervals;
        CellMeters = cellMeters;
        HillRings = hillRings;
        _coreEnd = nearIntervals * CoreEnd;
        _shelfStart = nearIntervals * ShelfStart;
        // Extra rings begin beyond the shoreline shelf, preserving every inner cell under the boat.
        _hillStart = _shelfStart + (hillRings ? HillRampIntervals : 0f);
        _horizonStart = hillRings ? halfIntervals - HillHorizonIntervals : halfIntervals * HorizonStart;
        _shelfStep = ShelfSlope / nearIntervals;
        _hillStep = hillRings ? HillCellMeters : _shelfStep;
        _nearGrowth = (_shelfStep - cellMeters) / (_shelfStart - _coreEnd);
        // A constant change of spacing per metre gives wind waves a longer transition beyond the shelf.
        _hillGrowth = Mathf.Log(_hillStep / _shelfStep) / HillRampIntervals;
        _shelfRadius = CoreRadius + 0.5f * (cellMeters + _shelfStep) * (_shelfStart - _coreEnd);
        _hillRadius = _shelfRadius + (hillRings ? (_hillStep - _shelfStep) / _hillGrowth : 0f);
        _horizonRadius = _hillRadius + _hillStep * (_horizonStart - _hillStart);
        float tail = halfIntervals - _horizonStart;
        _tailCurve = (1f - Mathf.Sqrt(_hillStep * tail / (ExtentMeters - _horizonRadius))) / tail;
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
        if (u >= 1f) return ExtentMeters;
        float ring = u * HalfIntervals;
        if (ring <= _coreEnd) return CellMeters * ring;
        if (ring < _shelfStart) return CoreRadius + RampDistance(ring - _coreEnd, CellMeters, _nearGrowth);
        if (ring < _hillStart) return _shelfRadius + _shelfStep * (Mathf.Exp(_hillGrowth * (ring - _shelfStart)) - 1f) / _hillGrowth;
        if (ring <= _horizonStart) return _hillRadius + _hillStep * (ring - _hillStart);
        float tail = ring - _horizonStart, scale = 1f - _tailCurve * tail;
        return _horizonRadius + _hillStep * tail / (scale * scale);
    }

    internal float Parameter(float r) => RingAtRadius(r) / HalfIntervals;

    private float RingAtRadius(float r)
    {
        if (r <= CoreRadius) return r / CellMeters;
        if (r < _shelfRadius) return _coreEnd + RampRing(r - CoreRadius, CellMeters, _nearGrowth);
        if (r < _hillRadius) return _shelfStart + Mathf.Log(HillRampStep(r) / _shelfStep) / _hillGrowth;
        if (r <= _horizonRadius) return _hillStart + (r - _hillRadius) / _hillStep;
        if (r >= ExtentMeters) return HalfIntervals;
        float tail = (r - _horizonRadius) / _hillStep;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return _horizonStart + 4f * tail / ((1f + root) * (1f + root));
    }

    internal float SpanAtRadius(float r)
    {
        if (r <= CoreRadius) return CellMeters;
        if (r < _shelfRadius) return RampStep(r - CoreRadius, CellMeters, _nearGrowth);
        if (r < _hillRadius) return HillRampStep(r);
        if (r <= _horizonRadius) return _hillStep;
        float tail = (Mathf.Min(r, ExtentMeters) - _horizonRadius) / _hillStep;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return 0.25f * _hillStep * root * (1f + root) * (1f + root);
    }

    internal Vector2 LimitOrbit(Vector2 relative, Vector2 orbit)
    {
        var travel = orbit.Abs();
        if (travel.X + travel.Y <= (OrbitEdgeKnee - 2f * OrbitLoadSmoothing) * CellMeters) return orbit;
        var edges = new Vector2(InwardEdgeMeters(relative.X), InwardEdgeMeters(relative.Y));
        var cells = travel / edges;
        const float smoothingSquared = OrbitLoadSmoothing * OrbitLoadSmoothing;
        float load = Mathf.Sqrt(cells.X * cells.X + smoothingSquared) + Mathf.Sqrt(cells.Y * cells.Y + smoothingSquared);
        if (load <= OrbitEdgeKnee) return orbit;
        const float shoulder = OrbitEdgeBudget - OrbitEdgeKnee;
        float response = shoulder / (load - OrbitEdgeKnee + shoulder);
        return orbit * ((OrbitEdgeBudget - shoulder * response) / load);
    }

    private float InwardEdgeMeters(float coordinate)
    {
        float radius = Mathf.Abs(coordinate);
        if (radius <= CoreRadius) return CellMeters;
        // With outward-growing spacing, the pitch at this vertex bounds the inward edge from above.
        // Stepping back by it reaches a pitch no greater than either incident edge.
        return SpanAtRadius(Mathf.Max(0f, radius - SpanAtRadius(radius)));
    }

    private float HillRampStep(float radius) => _shelfStep + _hillGrowth * (radius - _shelfRadius);

    private static float RampDistance(float ring, float step, float growth) => ring * (step + 0.5f * growth * ring);
    private static float RampStep(float distance, float step, float growth) => Mathf.Sqrt(step * step + 2f * growth * distance);
    private static float RampRing(float distance, float step, float growth) => 2f * distance / (step + RampStep(distance, step, growth));
}
