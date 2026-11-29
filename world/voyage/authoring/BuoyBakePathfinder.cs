#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class BuoyBakePathfinder(Rect2 bounds, Func<Vector2, Vector2, bool> canSweep)
{
    internal const float GridMeters = 32f;
    private static readonly Vector2I[] Neighbors =
    [
        new(-1, 0), new(0, -1), new(1, 0), new(0, 1),
        new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)
    ];
    private Vector2 Center(Vector2I cell) => bounds.Position + (Vector2)cell * GridMeters;

    internal Vector2[] Find(Vector2 start, Vector2 end)
    {
        if (start == end || !canSweep(start, start) || !canSweep(end, end))
            throw new InvalidDataException($"Invalid low-water route gate from {start} to {end}.");
        if (canSweep(start, end)) return [start, end];
        return Smooth(Search(start, end));
    }

    private Vector2[] Search(Vector2 start, Vector2 end)
    {
        var pending = new PriorityQueue<Vector2I, (float Distance, int Visit)>();
        var costs = new Dictionary<Vector2I, float>();
        var previous = new Dictionary<Vector2I, Vector2I>();
        var closed = new HashSet<Vector2I>();
        int visit = 0;
        var nearest = (Vector2I)((start - bounds.Position) / GridMeters).Round();
        foreach (var step in (Vector2I[])[Vector2I.Zero, ..Neighbors])
        {
            var cell = nearest + step;
            Vector2 position = Center(cell);
            if (!bounds.HasPoint(position) || !canSweep(start, position)) continue;
            costs.Add(cell, start.DistanceTo(position));
            pending.Enqueue(cell, (costs[cell] + position.DistanceTo(end), visit++));
        }
        while (pending.TryDequeue(out var cell, out _))
        {
            if (!closed.Add(cell)) continue;
            Vector2 position = Center(cell);
            if (position.DistanceTo(end) <= GridMeters * 2f && canSweep(position, end))
                return Recover(start, end, cell, previous);
            Extend(cell, end, costs, previous, closed, pending, ref visit);
        }
        throw new InvalidDataException($"No low-water route from {start} to {end} on the chart.");
    }

    private void Extend(Vector2I cell, Vector2 end, Dictionary<Vector2I, float> costs,
        Dictionary<Vector2I, Vector2I> previous, HashSet<Vector2I> closed,
        PriorityQueue<Vector2I, (float Distance, int Visit)> pending, ref int visit)
    {
        Vector2 point = Center(cell);
        foreach (var step in Neighbors)
        {
            Vector2I candidate = cell + step;
            Vector2 position = Center(candidate);
            float cost = costs[cell] + point.DistanceTo(position);
            if (closed.Contains(candidate) || !bounds.HasPoint(position)
                || (costs.TryGetValue(candidate, out float known) && cost >= known)
                || !canSweep(point, position)) continue;
            costs[candidate] = cost;
            previous[candidate] = cell;
            pending.Enqueue(candidate, (cost + position.DistanceTo(end), visit++));
        }
    }

    private Vector2[] Recover(Vector2 start, Vector2 end, Vector2I current, Dictionary<Vector2I, Vector2I> previous)
    {
        var chain = new List<Vector2> { end, Center(current) };
        while (previous.TryGetValue(current, out current)) chain.Add(Center(current));
        chain.Add(start);
        chain.Reverse();
        return chain.ToArray();
    }

    private Vector2[] Smooth(Vector2[] chain)
    {
        var result = new List<Vector2> { chain[0] };
        int current = 0;
        while (current < chain.Length - 1)
        {
            int next = chain.Length - 1;
            while (next > current + 1 && !canSweep(chain[current], chain[next])) next--;
            if (chain[next] != chain[current]) result.Add(chain[next]);
            current = next;
        }
        return result.ToArray();
    }
}
#endif
