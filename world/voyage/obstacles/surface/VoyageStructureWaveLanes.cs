using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageStructureWaveLanes
{
    private const float SurveySpacing = 2f;
    private const int LateralFeatherLanes = 3;
    private const float DiffractedWeight = 0.48f;
    private const float ThinSectionMeters = 1.5f;
    private const float FullSectionMeters = 15f;
    private const float WakeCoreMeters = 18f;
    private const float ReturnCoreMeters = 12f;
    internal const float WakeReachMeters = 200f;
    internal const float ReturnReachMeters = 62f;
    internal Vector2 Heading { get; }
    internal float Elevation { get; }

    private readonly record struct Run(float Entry, float Exit, float Strength);
    private readonly Vector2 _across;
    private readonly Vector2 _first;
    private readonly Vector2I _size;
    private readonly Vector2[] _response;

    internal VoyageStructureWaveLanes(VoyageStructureWaterline section, Vector2 heading, float elevation)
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
        _response = BuildResponse(section, along);
    }

    private static int Samples(float length) => Mathf.CeilToInt(length / SurveySpacing) + 1;

    private Vector2[] BuildResponse(VoyageStructureWaterline section, Vector2 along)
    {
        // Tide or heading changes rebuild the response. The rolling chart atlas may sample it many times in between.
        var direct = new Vector2[_size.X * _size.Y];
        var runs = new List<Run>();
        for (int lane = 0; lane < _size.Y; lane++)
        {
            Survey(section, along, _first.Y + lane * SurveySpacing, runs);
            if (runs.Count == 0) continue;
            int row = lane * _size.X;
            for (int sample = 0; sample < _size.X; sample++)
                direct[row + sample] = OnLane(runs, _first.X + sample * SurveySpacing);
        }
        return FeatherAcross(direct);
    }

    private Vector2[] FeatherAcross(Vector2[] direct)
    {
        var response = new Vector2[direct.Length];
        int offset = _size.X * LateralFeatherLanes;
        for (int i = 0; i < direct.Length; i++)
        {
            Vector2 left = i >= offset ? direct[i - offset] : Vector2.Zero;
            Vector2 right = i + offset < direct.Length ? direct[i + offset] : Vector2.Zero;
            response[i] = direct[i].Max(left.Max(right) * DiffractedWeight);
        }
        return response;
    }

    private static Vector2 Project(Rect2 bounds, Vector2 axis)
    {
        float center = bounds.GetCenter().Dot(axis);
        float extent = (bounds.Size / 2f).Dot(axis.Abs());
        return new(center - extent, center + extent);
    }

    private void Survey(VoyageStructureWaterline section, Vector2 range, float across, List<Run> runs)
    {
        runs.Clear();
        Vector2 offset = _across * across;
        float previous = section.DistanceAt(offset + Heading * range.X, Elevation);
        float entry = range.X;
        for (float along = range.X + SurveySpacing; along <= range.Y + SurveySpacing; along += SurveySpacing)
        {
            float distance = section.DistanceAt(offset + Heading * along, Elevation);
            if ((distance < 0f) != (previous < 0f))
            {
                float edge = along - SurveySpacing * distance / (distance - previous);
                if (distance < 0f) entry = edge;
                else AddRun(runs, entry, edge);
            }
            previous = distance;
        }
    }

    private static void AddRun(List<Run> runs, float entry, float exit)
    {
        float strength = Mathf.SmoothStep(ThinSectionMeters, FullSectionMeters, exit - entry);
        if (strength > 0f) runs.Add(new(entry, exit, strength));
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

    private static Vector2 OnLane(List<Run> runs, float along)
    {
        Vector2 strongest = Vector2.Zero;
        foreach (var run in runs)
        {
            if (along < run.Entry - ReturnReachMeters) break;
            if (along > run.Exit + WakeReachMeters) continue;
            float middle = (run.Entry + run.Exit) / 2f;
            float wake = Mathf.SmoothStep(middle, run.Exit, along)
                * (1f - Mathf.SmoothStep(WakeCoreMeters, WakeReachMeters, along - run.Exit));
            float reflection = (1f - Mathf.SmoothStep(run.Entry, middle, along))
                * (1f - Mathf.SmoothStep(ReturnCoreMeters, ReturnReachMeters, run.Entry - along));
            strongest = strongest.Max(new Vector2(wake, reflection) * run.Strength);
        }
        return strongest;
    }
}
