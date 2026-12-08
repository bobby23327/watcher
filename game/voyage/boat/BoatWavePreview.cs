using Godot;
using System;
using System.Collections.Generic;

internal sealed class BoatSurfaceSamples
{
    private readonly Dictionary<Vector2, float> _heights;
    private Func<Vector2, float> _sampleHeight;
    internal Func<Vector2, float> Sample { get; }

    internal BoatSurfaceSamples(int capacity)
    {
        _heights = new(capacity);
        Sample = Read;
    }

    internal void Begin(Func<Vector2, float> sampleHeight)
    {
        _sampleHeight = sampleHeight;
        _heights.Clear();
    }

    private float Read(Vector2 position)
    {
        if (!_heights.TryGetValue(position, out float height))
        {
            height = _sampleHeight(position);
            _heights.Add(position, height);
        }
        return height;
    }
}

internal readonly record struct BoatSurfaceSample(Vector2 Position, float Height)
{
    private const float MaximumTemporalRiseRate = 8f;
    private const float MaximumContinuousGrade = 0.85f;

    internal static BoatSurfaceSample Read(Vector2 position, Func<Vector2, float> surfaceHeight)
    {
        float height = surfaceHeight(position);
        if (!float.IsFinite(height)) throw new InvalidOperationException("The launch needs a finite wave height.");
        return new(position, height);
    }

    internal bool TryRiseSince(BoatSurfaceSample previous, Func<Vector2, float> surfaceHeight, float seconds, out float rise)
    {
        rise = (Height - previous.Height) / seconds;
        if (Mathf.Abs(rise) <= MaximumTemporalRiseRate) return true;
        if (Position == previous.Position) return false;
        // A fast hull can advance up a smooth face faster than the surface rises at a fixed point.
        float oldPositionHeight = Read(previous.Position, surfaceHeight).Height;
        float temporalChange = Mathf.Abs(oldPositionHeight - previous.Height);
        float spatialChange = Mathf.Abs(Height - oldPositionHeight);
        return temporalChange <= MaximumTemporalRiseRate * seconds
            && spatialChange <= MaximumContinuousGrade * Position.DistanceTo(previous.Position);
    }

    internal BoatSurfaceSample Rebase(Vector2 shift) => this with { Position = Position + shift };
}

internal sealed class BoatWavePreview
{
    private enum Edge { Bow, Stern, Port, Starboard }

    internal const int MaximumExtraSamples = 4 * 4;
    private const float ColumnSpacingMeters = 2f;
    private const float BowColumnSpacingMeters = 2.5f;
    private const float PlaningBowReachMeters = 2.55f;
    private const float ObservationSeconds = 1f / 30f;
    private const float LeadFilterSeconds = 0.065f;
    private const float PlaningLeadFilterSeconds = 0.045f;
    private const float OrdinaryFilterSeconds = 0.13f;
    private const float SpatialLeadGain = 0.45f;
    private const float MaximumSpatialLeadMeters = 0.16f;
    private const float BowFaceGain = 0.9f;
    private const float MaximumBowLeadMeters = 0.70f;
    private const float MaximumPlaningBowLeadMeters = 0.78f;
    private const float FullBowRiseLeadMeters = 0.25f;
    private static readonly Vector2 IncomingRateRange = new(0.08f, 0.42f);

    private struct Column(Vector2 reference, Vector2 reach, int first, int second)
    {
        internal readonly Vector2 Reference = reference;
        internal readonly Vector2 Offset = reference + reach;
        internal readonly int First = first;
        internal readonly int Second = second;
        internal BoatSurfaceSample InsideFirst;
        internal BoatSurfaceSample InsideSecond;
        internal BoatSurfaceSample Outside;
        internal float Target;
        internal float Lead;
    }

    private readonly Column[] _columns;
    private readonly (int End, int Side, float EndWeight, float SideWeight)[] _weights;
    private float _elapsed;
    private bool _observed;

    internal float ApproachingBowFace => Mathf.SmoothStep(MaximumSpatialLeadMeters, FullBowRiseLeadMeters, _columns[(int)Edge.Bow].Lead);

    internal BoatWavePreview(Vector4[] probes, float centerZ)
    {
        float bow = centerZ, stern = centerZ, halfBeam = 0f;
        foreach (var probe in probes)
        {
            bow = Mathf.Min(bow, probe.Z);
            stern = Mathf.Max(stern, probe.Z);
            halfBeam = Mathf.Max(halfBeam, Mathf.Abs(probe.X));
        }
        _columns = [
            BuildColumn(probes, new(0f, bow), Vector2.Up * BowColumnSpacingMeters),
            BuildColumn(probes, new(0f, stern), Vector2.Down * ColumnSpacingMeters),
            BuildColumn(probes, new(-halfBeam, centerZ), Vector2.Left * ColumnSpacingMeters),
            BuildColumn(probes, new(halfBeam, centerZ), Vector2.Right * ColumnSpacingMeters),
        ];
        if (bow == centerZ || stern == centerZ) throw new InvalidOperationException("Wave preview requires bow and stern flotation columns.");
        _weights = new (int, int, float, float)[probes.Length];
        for (int i = 0; i < probes.Length; i++) _weights[i] = WeightsFor(probes[i], centerZ);
    }

    internal void Advance(Transform3D pose, Func<Vector2, float> surfaceHeight, ReadOnlySpan<BoatSurfaceSample> hull,
        float planingBlend, float delta)
    {
        _elapsed += delta;
        if (!_observed || _elapsed >= ObservationSeconds)
            Observe(pose, surfaceHeight, hull, planingBlend);
        float leadFilter = Mathf.Lerp(LeadFilterSeconds, PlaningLeadFilterSeconds, planingBlend);
        float blend = 1f - Mathf.Exp(-delta / leadFilter);
        float ordinaryBlend = 1f - Mathf.Exp(-delta / OrdinaryFilterSeconds);
        for (int i = 0; i < _columns.Length; i++)
        {
            ref var column = ref _columns[i];
            column.Lead = Mathf.Lerp(column.Lead, column.Target,
                i == (int)Edge.Bow && column.Target > MaximumSpatialLeadMeters ? blend : ordinaryBlend);
        }
    }

    private void Observe(Transform3D pose, Func<Vector2, float> surfaceHeight, ReadOnlySpan<BoatSurfaceSample> hull, float planingBlend)
    {
        float yaw = pose.Basis.GetEuler().Y;
        Vector2 forward = BoatDrive.Forward(yaw);
        Vector2 starboard = BoatDrive.Across(forward);
        var center = new Vector2(pose.Origin.X, pose.Origin.Z);
        float maximumBowLead = Mathf.Lerp(MaximumBowLeadMeters, MaximumPlaningBowLeadMeters, planingBlend);
        for (int i = 0; i < _columns.Length; i++)
        {
            ref var column = ref _columns[i];
            var first = hull[column.First];
            var second = hull[column.Second];
            float reach = i == (int)Edge.Bow ? PlaningBowReachMeters * planingBlend : 0f;
            var outside = BoatSurfaceSample.Read(center + starboard * column.Offset.X - forward * (column.Offset.Y - reach), surfaceHeight);
            if (_observed) column.Target = IncomingLead(column, first, second, outside, surfaceHeight, (Edge)i, maximumBowLead);
            column.InsideFirst = first;
            column.InsideSecond = second;
            column.Outside = outside;
        }
        _observed = true;
        _elapsed = 0f;
    }

    private float IncomingLead(in Column previous, BoatSurfaceSample first, BoatSurfaceSample second,
        BoatSurfaceSample outside, Func<Vector2, float> surfaceHeight, Edge edge, float maximumBowLead)
    {
        if (!outside.TryRiseSince(previous.Outside, surfaceHeight, _elapsed, out float outsideRate)
            || !first.TryRiseSince(previous.InsideFirst, surfaceHeight, _elapsed, out float firstRate)) return 0f;
        float secondRate = firstRate;
        if (previous.First != previous.Second
            && !second.TryRiseSince(previous.InsideSecond, surfaceHeight, _elapsed, out secondRate)) return 0f;
        float difference = outside.Height - (first.Height + second.Height) * 0.5f;
        // For an inward-traveling face, the outer height difference and the rise between columns point the same way.
        float insideRate = (firstRate + secondRate) * 0.5f;
        float approach = Mathf.Sign(difference) * 0.5f * (insideRate + outsideRate);
        float confidence = Mathf.SmoothStep(IncomingRateRange.X, IncomingRateRange.Y, approach);
        if (edge == Edge.Bow && SpatialLeadGain * difference > MaximumSpatialLeadMeters)
        {
            float excess = difference - MaximumSpatialLeadMeters / SpatialLeadGain;
            return confidence * Mathf.Min(MaximumSpatialLeadMeters + BowFaceGain * excess, maximumBowLead);
        }
        return confidence * Mathf.Clamp(SpatialLeadGain * difference, -MaximumSpatialLeadMeters, MaximumSpatialLeadMeters);
    }

    internal float LeadAt(int index)
    {
        var weights = _weights[index];
        return _columns[weights.End].Lead * weights.EndWeight + _columns[weights.Side].Lead * weights.SideWeight;
    }

    private (int End, int Side, float EndWeight, float SideWeight) WeightsFor(Vector4 probe, float centerZ)
    {
        float along = probe.Z - centerZ;
        int end = (int)(along < 0f ? Edge.Bow : Edge.Stern);
        int side = (int)(probe.X < 0f ? Edge.Port : Edge.Starboard);
        float endWeight = Mathf.Min(1f, Mathf.Abs(along / (_columns[end].Reference.Y - centerZ)));
        float sideWeight = Mathf.Min(1f, Mathf.Abs(probe.X / _columns[side].Reference.X));
        return (end, side, endWeight, sideWeight);
    }

    internal void Reset()
    {
        _observed = false;
        _elapsed = 0f;
        for (int i = 0; i < _columns.Length; i++)
            _columns[i].Target = _columns[i].Lead = 0f;
    }

    internal void Rebase(Vector2 shift)
    {
        if (!_observed) return;
        for (int i = 0; i < _columns.Length; i++)
        {
            ref var column = ref _columns[i];
            column.InsideFirst = column.InsideFirst.Rebase(shift);
            column.InsideSecond = column.InsideSecond.Rebase(shift);
            column.Outside = column.Outside.Rebase(shift);
        }
    }

    private static Column BuildColumn(Vector4[] hull, Vector2 target, Vector2 direction)
    {
        int first = FindProbe(hull, target, direction.X > 0f);
        int second = direction.X == 0f ? FindProbe(hull, target, starboard: true) : first;
        var a = hull[first];
        var b = hull[second];
        return new Column(new Vector2(a.X + b.X, a.Z + b.Z) * 0.5f, direction, first, second);
    }

    private static int FindProbe(Vector4[] hull, Vector2 target, bool starboard)
    {
        float nearest = float.PositiveInfinity;
        int index = -1;
        for (int i = 0; i < hull.Length; i++)
        {
            var probe = hull[i];
            if (probe.X == 0f || (probe.X > 0f) != starboard) continue;
            float distance = target.DistanceSquaredTo(new Vector2(probe.X, probe.Z));
            if (distance >= nearest) continue;
            nearest = distance;
            index = i;
        }
        return index >= 0 ? index : throw new InvalidOperationException("Wave preview requires hull probes on both sides.");
    }
}
