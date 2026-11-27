using Godot;
using System;

internal sealed class BoatWavePreview
{
    private enum Edge { Bow, Stern, Port, Starboard }

    private const float ColumnSpacingMeters = 2f;
    private const float BowColumnSpacingMeters = 2.5f;
    private const float ObservationSeconds = 1f / 30f;
    private const float LeadFilterSeconds = 0.065f;
    private const float OrdinaryFilterSeconds = 0.13f;
    private const float SpatialLeadGain = 0.45f;
    private const float MaximumSpatialLeadMeters = 0.16f;
    private const float BowFaceGain = 0.9f;
    private const float MaximumBowLeadMeters = 0.70f;
    private const float FullBowRiseLeadMeters = 0.25f;
    private static readonly Vector2 IncomingRateRange = new(0.08f, 0.42f);
    internal const float MaximumContinuousRiseRate = 8f;

    private struct Column(Vector2 reference, Vector2 reach, int first, int second)
    {
        internal readonly Vector2 Reference = reference;
        internal readonly Vector2 Offset = reference + reach;
        internal readonly int First = first;
        internal readonly int Second = second;
        internal float Inside;
        internal float Outside;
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

    internal void Advance(Transform3D pose, Func<Vector2, float> surfaceHeight, ReadOnlySpan<float> hull, float delta)
    {
        _elapsed += delta;
        if (!_observed || _elapsed >= ObservationSeconds)
            Observe(pose, surfaceHeight, hull);
        float blend = 1f - Mathf.Exp(-delta / LeadFilterSeconds);
        float ordinaryBlend = 1f - Mathf.Exp(-delta / OrdinaryFilterSeconds);
        for (int i = 0; i < _columns.Length; i++)
        {
            ref var column = ref _columns[i];
            column.Lead = Mathf.Lerp(column.Lead, column.Target,
                i == (int)Edge.Bow && column.Target > MaximumSpatialLeadMeters ? blend : ordinaryBlend);
        }
    }

    private void Observe(Transform3D pose, Func<Vector2, float> surfaceHeight, ReadOnlySpan<float> hull)
    {
        float yaw = pose.Basis.GetEuler().Y;
        Vector2 forward = BoatDrive.Forward(yaw);
        Vector2 starboard = BoatDrive.Across(forward);
        var center = new Vector2(pose.Origin.X, pose.Origin.Z);
        for (int i = 0; i < _columns.Length; i++)
        {
            ref var column = ref _columns[i];
            float inside = (hull[column.First] + hull[column.Second]) * 0.5f;
            float outside = surfaceHeight(center + starboard * column.Offset.X - forward * column.Offset.Y);
            if (!float.IsFinite(outside)) throw new InvalidOperationException("Wave preview requires a finite water height.");
            if (_observed) column.Target = IncomingLead(column, inside, outside, _elapsed, (Edge)i);
            column.Inside = inside;
            column.Outside = outside;
        }
        _observed = true;
        _elapsed = 0f;
    }

    private static float IncomingLead(in Column previous, float inside, float outside, float seconds, Edge edge)
    {
        float difference = outside - inside;
        float insideRate = (inside - previous.Inside) / seconds;
        float outsideRate = (outside - previous.Outside) / seconds;
        if (Mathf.Max(Mathf.Abs(insideRate), Mathf.Abs(outsideRate)) > MaximumContinuousRiseRate) return 0f;
        // For an inward-traveling face, the outer height difference and the rise between columns point the same way.
        float approach = Mathf.Sign(difference) * 0.5f * (insideRate + outsideRate);
        float confidence = Mathf.SmoothStep(IncomingRateRange.X, IncomingRateRange.Y, approach);
        if (edge == Edge.Bow && SpatialLeadGain * difference > MaximumSpatialLeadMeters)
        {
            float excess = difference - MaximumSpatialLeadMeters / SpatialLeadGain;
            return confidence * Mathf.Min(MaximumSpatialLeadMeters + BowFaceGain * excess, MaximumBowLeadMeters);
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
