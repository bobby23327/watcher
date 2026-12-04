using Godot;
using System.Collections.Generic;

internal sealed class FlotsamCoastalContact
{
    private readonly record struct Shore(int Coast, Rect2 Bounds, Vector2[] Points);
    private readonly Shore[] _shores;

    internal FlotsamCoastalContact(VoyageChart chart)
    {
        var shores = new List<Shore>();
        for (int i = 0; i < chart.Coasts.Count; i++)
        {
            var coast = chart.Coasts[i];
            AddShore(shores, i, coast, coast.Shoreline);
            AddShore(shores, i, coast, coast.SecondaryShoreline);
        }
        _shores = shores.ToArray();
    }

    private static void AddShore(List<Shore> shores, int index, VoyageCoastDefinition coast, Vector2[] outline)
    {
        if (outline.Length == 0) return;
        var points = new Vector2[outline.Length];
        for (int i = 0; i < points.Length; i++) points[i] = outline[i] + coast.Center;
        shores.Add(new(index, coast.CoastalBounds, points));
    }

    internal bool TryContact(Vector2 from, Vector2 to, out Vector2 point, out int coast)
    {
        float first = 1f;
        coast = -1;
        var segment = new Rect2(from.Min(to), (to - from).Abs()).Grow(0.01f);
        foreach (var shore in _shores)
        {
            if (!shore.Bounds.Intersects(segment)) continue;
            float contact = FirstIntersection(from, to - from, shore.Points, first);
            if (contact >= first) continue;
            first = contact;
            coast = shore.Coast;
        }
        point = from.Lerp(to, first);
        return coast >= 0;
    }

    private static float FirstIntersection(Vector2 from, Vector2 delta, Vector2[] shape, float first)
    {
        var previous = shape[^1];
        foreach (var vertex in shape)
        {
            Vector2 edge = vertex - previous, offset = previous - from;
            previous = vertex;
            float cross = delta.Cross(edge);
            if (cross == 0f) continue;
            float along = offset.Cross(edge) / cross;
            float across = offset.Cross(delta) / cross;
            if (along >= 0f && along < first && across is >= 0f and <= 1f) first = along;
        }
        return first;
    }
}
