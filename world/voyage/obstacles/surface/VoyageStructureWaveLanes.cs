using Godot;
using System;
using System.Buffers;

internal sealed class VoyageStructureWaveLanes
{
    private const float SurveySpacing = 2f;
    private const int LateralFeatherLanes = 3;
    private const float DiffractedWeight = 0.48f;
    private const float ThinSectionMeters = 1.5f;
    private const float FullSectionMeters = 15f;
    private const float CoastFrontInsetMeters = 4f;
    private const float CoastFrontWidthMeters = 6f;
    private const float WakeCoreMeters = 18f;
    private const float ReturnCoreMeters = 12f;
    internal const float WakeReachMeters = 200f;
    internal const float ReturnReachMeters = 62f;
    internal Vector2 Heading { get; }
    internal float Elevation { get; }

    private readonly record struct Run(float Entry, float Exit, float Strength);
    private readonly record struct LanePoint(float Wake, float DownstreamWake, float Reflection);
    private readonly Vector2 _across;
    private readonly Vector2 _first;
    private readonly Vector2I _size;
    private readonly Vector2[] _response;

    internal VoyageStructureWaveLanes(IWaterlineSection section, Vector2 heading, float elevation, bool shore)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (!heading.IsFinite() || !heading.IsNormalized())
            throw new ArgumentOutOfRangeException(nameof(heading), "A wave lane requires a unit heading.");
        if (!float.IsFinite(elevation)) throw new ArgumentOutOfRangeException(nameof(elevation));
        Heading = heading;
        Elevation = elevation;
        _across = new(-heading.Y, heading.X);
        var along = Project(section.Bounds, heading);
        var lateral = Project(section.Bounds, _across);
        _first = new(along.X - ReturnReachMeters, lateral.X);
        _size = new(Samples(along.Y + WakeReachMeters - _first.X), Samples(lateral.Y - _first.Y));
        _response = BuildResponse(section, along, shore);
    }

    private static int Samples(float length) => Mathf.CeilToInt(length / SurveySpacing) + 1;

    private Vector2[] BuildResponse(IWaterlineSection section, Vector2 along, bool shore)
    {
        int length = checked(_size.X * _size.Y);
        var direct = ArrayPool<LanePoint>.Shared.Rent(length);
        var runs = ArrayPool<Run>.Shared.Rent(Samples(along.Y - along.X));
        try
        {
            var points = direct.AsSpan(0, length);
            points.Clear();
            SurveyLanes(section, along, shore, points, runs);
            return FeatherAcross(points);
        }
        finally
        {
            ArrayPool<LanePoint>.Shared.Return(direct);
            ArrayPool<Run>.Shared.Return(runs);
        }
    }

    private void SurveyLanes(IWaterlineSection section, Vector2 along, bool shore, Span<LanePoint> direct, Span<Run> runs)
    {
        for (int lane = 0; lane < _size.Y; lane++)
        {
            int count = Survey(section, along, _first.Y + lane * SurveySpacing, runs);
            if (count == 0) continue;
            int row = lane * _size.X;
            for (int sample = 0; sample < _size.X; sample++)
                direct[row + sample] = OnLane(runs[..count], _first.X + sample * SurveySpacing, shore);
        }
    }

    private Vector2[] FeatherAcross(ReadOnlySpan<LanePoint> direct)
    {
        var response = new Vector2[direct.Length];
        int offset = _size.X * LateralFeatherLanes;
        for (int i = 0; i < direct.Length; i++)
        {
            LanePoint center = direct[i];
            LanePoint left = i >= offset ? direct[i - offset] : default;
            LanePoint right = i + offset < direct.Length ? direct[i + offset] : default;
            // Only downstream leeward wake diffracts laterally so solid interiors never bleed onto windward faces.
            float wake = Mathf.Max(center.Wake, Mathf.Max(left.DownstreamWake, right.DownstreamWake) * DiffractedWeight);
            float reflection = Mathf.Max(center.Reflection, Mathf.Max(left.Reflection, right.Reflection) * DiffractedWeight);
            response[i] = new(wake, reflection);
        }
        return response;
    }

    private static Vector2 Project(Rect2 bounds, Vector2 axis)
    {
        float center = bounds.GetCenter().Dot(axis);
        float extent = (bounds.Size / 2f).Dot(axis.Abs());
        return new(center - extent, center + extent);
    }

    private int Survey(IWaterlineSection section, Vector2 range, float across, Span<Run> runs)
    {
        int count = 0;
        Vector2 offset = _across * across;
        float previous = section.SignedAt(offset + Heading * range.X, Elevation);
        float entry = range.X;
        for (float along = range.X + SurveySpacing; along <= range.Y + SurveySpacing; along += SurveySpacing)
        {
            float distance = section.SignedAt(offset + Heading * along, Elevation);
            if (WaterlineContact.TryCrossing(previous, distance, out float fraction))
            {
                float edge = along - SurveySpacing * (1f - fraction);
                if (distance <= 0f) entry = edge;
                else
                {
                    float strength = Mathf.SmoothStep(ThinSectionMeters, FullSectionMeters, edge - entry);
                    if (strength > 0f) runs[count++] = new(entry, edge, strength);
                }
            }
            previous = distance;
        }
        return count;
    }

    internal Vector2 Sample(Vector2 local)
    {
        var coordinates = (new Vector2(local.Dot(Heading), local.Dot(_across)) - _first) / SurveySpacing;
        int x = Mathf.FloorToInt(coordinates.X), y = Mathf.FloorToInt(coordinates.Y);
        if (x < 0 || y < 0 || x >= _size.X - 1 || y >= _size.Y - 1) return Vector2.Zero;
        int row = y * _size.X + x;
        Vector2 a = _response[row].Lerp(_response[row + 1], coordinates.X - x);
        Vector2 b = _response[row + _size.X].Lerp(_response[row + _size.X + 1], coordinates.X - x);
        return a.Lerp(b, coordinates.Y - y);
    }

    private static LanePoint OnLane(ReadOnlySpan<Run> runs, float along, bool shore)
    {
        float wake = 0f, downstreamWake = 0f, reflection = 0f;
        foreach (var run in runs)
        {
            if (along < run.Entry - ReturnReachMeters) break;
            if (along > run.Exit + WakeReachMeters) continue;
            float middle = (run.Entry + run.Exit) / 2f;
            float shadowStart = shore ? Mathf.Min(run.Entry + CoastFrontInsetMeters, middle) : middle;
            float shadowFull = shore ? Mathf.Min(shadowStart + CoastFrontWidthMeters, run.Exit) : run.Exit;
            float rawWake = Mathf.SmoothStep(shadowStart, shadowFull, along)
                * (1f - Mathf.SmoothStep(WakeCoreMeters, WakeReachMeters, along - run.Exit)) * run.Strength;
            float rear = Mathf.SmoothStep(run.Exit - SurveySpacing, run.Exit + SurveySpacing, along);
            float rawReflection = (1f - Mathf.SmoothStep(run.Entry, middle, along))
                * (1f - Mathf.SmoothStep(ReturnCoreMeters, ReturnReachMeters, run.Entry - along)) * run.Strength;
            wake = Mathf.Max(wake, rawWake);
            downstreamWake = Mathf.Max(downstreamWake, rawWake * rear);
            reflection = Mathf.Max(reflection, rawReflection);
        }
        return new(wake, downstreamWake, reflection);
    }
}
