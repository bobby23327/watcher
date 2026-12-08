using Godot;
using System;

internal readonly struct OceanSurfaceGrid
{
    internal const float MinimumCellMeters = 0.22f;
    internal const float MaximumInnerScale = 112f;
    internal const float ExtentMeters = 8234f;
    internal const int CoastSubdivisions = 176, VoyageSubdivisions = 168, HillSubdivisions = 176;
    internal const float CoastReferenceHalfIntervals = 191.5f, VoyageReferenceHalfIntervals = 127.5f,
        HillReferenceHalfIntervals = 167.5f;
    internal const float PreservedRings = 54.5f;
    private const float CoreEnd = 0.25f, ShelfStart = 0.65f, HorizonStart = 0.76f;
    private const float ShelfSlope = 240f;
    private const float HillRampIntervals = 16f, HillHorizonIntervals = 9f, HillCellMeters = 22f;
    private const float AxisAnchorEndScale = 2f;
    private const float AnchorBlendStartCells = 16f, AnchorBlendEndCells = 34f;
    // The budgets sum to 0.45 when all three bands use the actual edges.
    private readonly record struct OrbitBand(float Budget, float Knee, float FloorMeters);
    private readonly record struct OrbitLimit(float Scale, float Load, float Response, Vector2 Edges, Vector2 Cells, Vector2 Magnitude)
    {
        internal Vector2 ApplyVelocity(Vector2 travel, Vector2 velocity)
        {
            if (Load == 0f) return velocity;
            float loadSlope = (Response * Response - Scale) / Load;
            var scaleGradient = (Cells / Magnitude / Edges) * loadSlope;
            return velocity * Scale + travel * scaleGradient.Dot(velocity);
        }
    }

    private static readonly OrbitBand SwellOrbit = new(0.27f, 0.18f, 5.8f);
    private static readonly OrbitBand WindOrbit = new(0.10f, 0.07f, 1.8f);
    private static readonly OrbitBand DetailOrbit = new(0.08f, 0.05f, 0f);
    private const float OrbitLoadSmoothing = 0.01f;
    private const float PitchFloorBlendMeters = 0.10f;
    private readonly float _coreEnd, _shelfStart, _hillStart, _horizonStart;
    private readonly float _shelfStep, _hillStep, _nearGrowth, _hillGrowth;
    private readonly float _shelfRadius, _hillRadius, _horizonRadius, _tailCurve;
    private readonly float _referenceHalfIntervals, _ringExpansion, _preservedRadius;
    internal float HalfIntervals { get; }
    internal float CellMeters { get; }
    internal bool HillRings { get; }
    internal float RemovedIntervals => _referenceHalfIntervals - HalfIntervals;
    internal float CoreRadius => CellMeters * _coreEnd;
    private float AnchorBlendStartRadius => CoreRadius + AnchorBlendStartCells * CellMeters;
    private float AnchorBlendEndRadius => CoreRadius + AnchorBlendEndCells * CellMeters;

    internal OceanSurfaceGrid(float halfIntervals, float cellMeters, bool hillRings = false, float removedIntervals = 0f)
    {
        _referenceHalfIntervals = CheckReferenceHalfIntervals(halfIntervals, hillRings, removedIntervals);
        float nearIntervals = hillRings ? VoyageReferenceHalfIntervals : _referenceHalfIntervals;
        if (!(cellMeters > 0f && cellMeters * nearIntervals <= MaximumInnerScale + 0.001f))
            throw new ArgumentOutOfRangeException(nameof(cellMeters), "The near-water spacing must fit the shore grid.");
        HalfIntervals = halfIntervals;
        CellMeters = cellMeters;
        HillRings = hillRings;
        _coreEnd = nearIntervals * CoreEnd;
        _shelfStart = nearIntervals * ShelfStart;
        // The hill profile starts from the same shoreline shelf as the plain voyage profile.
        _hillStart = _shelfStart + (hillRings ? HillRampIntervals : 0f);
        _horizonStart = hillRings ? _referenceHalfIntervals - HillHorizonIntervals : _referenceHalfIntervals * HorizonStart;
        _shelfStep = ShelfSlope / nearIntervals;
        _hillStep = hillRings ? HillCellMeters : _shelfStep;
        _nearGrowth = (_shelfStep - cellMeters) / (_shelfStart - _coreEnd);
        // A constant change of spacing per metre gives wind waves a longer transition beyond the shelf.
        _hillGrowth = Mathf.Log(_hillStep / _shelfStep) / HillRampIntervals;
        _shelfRadius = CoreRadius + 0.5f * (cellMeters + _shelfStep) * (_shelfStart - _coreEnd);
        _hillRadius = _shelfRadius + (hillRings ? (_hillStep - _shelfStep) / _hillGrowth : 0f);
        _horizonRadius = _hillRadius + _hillStep * (_horizonStart - _hillStart);
        float tail = _referenceHalfIntervals - _horizonStart;
        _tailCurve = (1f - Mathf.Sqrt(_hillStep * tail / (ExtentMeters - _horizonRadius))) / tail;
        float compactedTail = halfIntervals - PreservedRings;
        _ringExpansion = removedIntervals > 0f ? removedIntervals / (compactedTail * compactedTail) : 0f;
        _preservedRadius = ReferenceRadius(PreservedRings);
    }

    private static float CheckReferenceHalfIntervals(float halfIntervals, bool hillRings, float removedIntervals)
    {
        if (!float.IsFinite(removedIntervals) || removedIntervals < 0f)
            throw new ArgumentOutOfRangeException(nameof(removedIntervals));
        if (!(halfIntervals > 0f && (removedIntervals == 0f || halfIntervals > PreservedRings)))
            throw new ArgumentOutOfRangeException(nameof(halfIntervals), "The compacted mesh must contain the preserved near-water rings.");
        float reference = halfIntervals + removedIntervals;
        if (hillRings && reference != HillReferenceHalfIntervals)
            throw new ArgumentOutOfRangeException(nameof(halfIntervals), "The hill rings need the voyage hill profile.");
        return reference;
    }

    internal float Radius(float u)
    {
        if (u >= 1f) return ExtentMeters;
        float ring = u * HalfIntervals;
        float extra = Mathf.Max(0f, ring - PreservedRings);
        // The quadratic remap preserves positions and spacing at the transition out of the near grid.
        return ReferenceRadius(ring + _ringExpansion * extra * extra);
    }

    private float ReferenceRadius(float ring)
    {
        if (ring >= _referenceHalfIntervals) return ExtentMeters;
        if (ring <= _coreEnd) return CellMeters * ring;
        if (ring < _shelfStart) return CoreRadius + RampDistance(ring - _coreEnd, CellMeters, _nearGrowth);
        if (ring < _hillStart) return _shelfRadius + _shelfStep * (Mathf.Exp(_hillGrowth * (ring - _shelfStart)) - 1f) / _hillGrowth;
        if (ring <= _horizonStart) return _hillRadius + _hillStep * (ring - _hillStart);
        float tail = ring - _horizonStart, scale = 1f - _tailCurve * tail;
        return _horizonRadius + _hillStep * tail / (scale * scale);
    }

    internal float Parameter(float r)
    {
        float ring = ReferenceRingAtRadius(r);
        if (_ringExpansion == 0f || ring <= PreservedRings) return ring / HalfIntervals;
        float extra = ring - PreservedRings;
        float compacted = 2f * extra / (1f + ExpansionRate(extra));
        return (PreservedRings + compacted) / HalfIntervals;
    }

    internal Vector2 SourcePoint(Vector2 rings, Vector2 center)
    {
        if (SquareRadius(rings) <= _coreEnd)
            return (AnchorIndex(center) + rings.Floor() + Vector2.One * 0.5f) * CellMeters;
        var local = new Vector2(SignedRadius(rings.X), SignedRadius(rings.Y));
        if (SquareRadius(local) >= AnchorBlendEndRadius) return center + local;
        return center + local + (AnchorIndex(center) * CellMeters - center) * AnchorWeight(local);
    }

    private Vector2 AnchorIndex(Vector2 center) => (center / CellMeters + Vector2.One * 0.5f).Floor();
    private float SignedRadius(float ring) => Mathf.Sign(ring) * Radius(Mathf.Abs(ring) / HalfIntervals);
    private static float SquareRadius(Vector2 point) => Mathf.Max(Mathf.Abs(point.X), Mathf.Abs(point.Y));

    private Vector2 AnchorWeight(Vector2 local)
    {
        // Keep the near-axis alignment while ending its influence along the full row or column.
        float cross = 1f - Mathf.SmoothStep(AnchorBlendStartRadius, AnchorBlendEndRadius, SquareRadius(local));
        float axisEnd = CoreRadius * AxisAnchorEndScale;
        return cross * new Vector2(1f - Mathf.SmoothStep(CoreRadius, axisEnd, Mathf.Abs(local.X)),
            1f - Mathf.SmoothStep(CoreRadius, axisEnd, Mathf.Abs(local.Y)));
    }

    private float ReferenceRingAtRadius(float r)
    {
        if (r <= CoreRadius) return r / CellMeters;
        if (r < _shelfRadius) return _coreEnd + RampRing(r - CoreRadius, CellMeters, _nearGrowth);
        if (r < _hillRadius) return _shelfStart + Mathf.Log(HillRampStep(r) / _shelfStep) / _hillGrowth;
        if (r <= _horizonRadius) return _hillStart + (r - _hillRadius) / _hillStep;
        if (r >= ExtentMeters) return _referenceHalfIntervals;
        float tail = (r - _horizonRadius) / _hillStep;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return _horizonStart + 4f * tail / ((1f + root) * (1f + root));
    }

    internal float SpanAtRadius(float r)
    {
        float span = ReferenceSpanAtRadius(r);
        if (_ringExpansion == 0f || r <= _preservedRadius) return span;
        return span * ExpansionRate(ReferenceRingAtRadius(r) - PreservedRings);
    }

    private float ExpansionRate(float extra) => Mathf.Sqrt(1f + 4f * _ringExpansion * extra);

    private float ReferenceSpanAtRadius(float r)
    {
        if (r <= CoreRadius) return CellMeters;
        if (r < _shelfRadius) return RampStep(r - CoreRadius, CellMeters, _nearGrowth);
        if (r < _hillRadius) return HillRampStep(r);
        if (r <= _horizonRadius) return _hillStep;
        float tail = (Mathf.Min(r, ExtentMeters) - _horizonRadius) / _hillStep;
        float root = Mathf.Sqrt(1f + 4f * _tailCurve * tail);
        return 0.25f * _hillStep * root * (1f + root) * (1f + root);
    }

    internal Vector2 LimitOrbit(Vector2 relative, BandedWaveDisplacement wave, float openWater)
    {
        if (IsUnrestricted(wave.Swell, CellMeters, SwellOrbit.Knee) && IsUnrestricted(wave.Wind, CellMeters, WindOrbit.Knee)
            && IsUnrestricted(wave.Detail, CellMeters, DetailOrbit.Knee))
            return Horizontal(wave.Total);
        var edges = new Vector2(InwardEdgeMeters(relative.X), InwardEdgeMeters(relative.Y));
        return LimitOrbitAtEdges(wave, edges, openWater);
    }

    internal static Vector2 LimitUniformOrbit(BandedWaveDisplacement wave, float pitch, float openWater) =>
        LimitOrbitAtEdges(wave, new Vector2(pitch, pitch), openWater);

    internal static Vector2 LimitUniformOrbitVelocity(BandedWaveDisplacement wave, BandedWaveDisplacement velocity,
        float pitch, float openWater)
    {
        var edges = new Vector2(pitch, pitch);
        return LimitBandVelocity(wave.Swell, velocity.Swell, edges, openWater, SwellOrbit)
            + LimitBandVelocity(wave.Wind, velocity.Wind, edges, openWater, WindOrbit)
            + LimitBandVelocity(wave.Detail, velocity.Detail, edges, openWater, DetailOrbit);
    }

    private static Vector2 LimitBandVelocity(Vector3 displacement, Vector3 velocity, Vector2 edges, float openWater, OrbitBand band) =>
        BandLimit(displacement, edges, openWater, band).ApplyVelocity(Horizontal(displacement), Horizontal(velocity));

    private static Vector2 LimitOrbitAtEdges(BandedWaveDisplacement wave, Vector2 edges, float openWater) =>
        LimitBandOrbit(wave.Swell, edges, openWater, SwellOrbit) + LimitBandOrbit(wave.Wind, edges, openWater, WindOrbit)
            + LimitBandOrbit(wave.Detail, edges, openWater, DetailOrbit);

    private static bool IsUnrestricted(Vector3 displacement, float pitch, float knee) =>
        Mathf.Abs(displacement.X) + Mathf.Abs(displacement.Z) <= (knee - 2f * OrbitLoadSmoothing) * pitch;

    private static Vector2 LimitBandOrbit(Vector3 displacement, Vector2 edges, float openWater, OrbitBand band) =>
        Horizontal(displacement) * BandLimit(displacement, edges, openWater, band).Scale;

    private static OrbitLimit BandLimit(Vector3 displacement, Vector2 edges, float openWater, OrbitBand band)
    {
        if (IsUnrestricted(displacement, Mathf.Min(edges.X, edges.Y), band.Knee)) return new(1f, 0f, 0f, default, default, default);
        float floor = band.FloorMeters * openWater;
        edges = new(EdgeWithFloor(edges.X, floor), EdgeWithFloor(edges.Y, floor));
        var cells = Horizontal(displacement) / edges;
        const float smoothingSquared = OrbitLoadSmoothing * OrbitLoadSmoothing;
        var magnitude = new Vector2(Mathf.Sqrt(cells.X * cells.X + smoothingSquared), Mathf.Sqrt(cells.Y * cells.Y + smoothingSquared));
        float load = magnitude.X + magnitude.Y;
        if (load <= band.Knee) return new(1f, 0f, 0f, default, default, default);
        float shoulder = band.Budget - band.Knee;
        float response = shoulder / (load - band.Knee + shoulder);
        return new((band.Budget - shoulder * response) / load, load, response, edges, cells, magnitude);
    }

    private static float EdgeWithFloor(float edge, float floor)
    {
        float extra = Mathf.Max(0f, floor - edge);
        float t = Mathf.Min(extra / PitchFloorBlendMeters, 1f);
        return edge + extra * (t * (2f - t));
    }

    private static Vector2 Horizontal(Vector3 displacement) => new(displacement.X, displacement.Z);

    private float InwardEdgeMeters(float coordinate)
    {
        float radius = Mathf.Abs(coordinate);
        if (radius <= CoreRadius) return CellMeters;
        // The source profile is a conservative spacing bound for the compacted mesh.
        return ReferenceSpanAtRadius(Mathf.Max(0f, radius - ReferenceSpanAtRadius(radius)));
    }

    private float HillRampStep(float radius) => _shelfStep + _hillGrowth * (radius - _shelfRadius);

    private static float RampDistance(float ring, float step, float growth) => ring * (step + 0.5f * growth * ring);
    private static float RampStep(float distance, float step, float growth) => Mathf.Sqrt(step * step + 2f * growth * distance);
    private static float RampRing(float distance, float step, float growth) => 2f * distance / (step + RampStep(distance, step, growth));
}
