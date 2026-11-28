using Godot;
using System.Collections.Generic;

// A closed dry component has water on every side, so a single strike can wrap around its centre.
internal sealed class CoastalIslets(CoastalBathymetry bed, float rise)
{
    // Larger outcrops have distinct incident and lee faces. Only a compact toe shares one ring.
    private const int MaxSpanCells = 3;
    private static readonly Vector2I[] Cardinal = [Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down];
    private readonly Dictionary<Vector2I, Vector2?> _classified = new();

    internal Vector2? CenterAt(Vector2 dryTexelCenter)
    {
        var origin = (Vector2I)dryTexelCenter.Floor();
        if (_classified.TryGetValue(origin, out var known)) return known;
        var visited = new HashSet<Vector2I> { origin };
        Vector2? center = Trace(origin, visited);
        foreach (var cell in visited) _classified[cell] = center;
        return center;
    }

    private Vector2? Trace(Vector2I origin, HashSet<Vector2I> visited)
    {
        var queue = new Queue<Vector2I>();
        queue.Enqueue(origin);
        Vector2I low = origin, high = origin;
        Vector2 sum = Vector2.Zero;
        while (queue.TryDequeue(out var p))
        {
            low = low.Min(p);
            high = high.Max(p);
            if (high.X - low.X >= MaxSpanCells || high.Y - low.Y >= MaxSpanCells) return null;
            sum += (Vector2)p + Vector2.One * 0.5f;
            foreach (var d in Cardinal)
            {
                var next = p + d;
                if (visited.Contains(next)) continue;
                if (_classified.TryGetValue(next, out var known)) return known;
                if (bed.SampleWaterColumn((Vector2)next + Vector2.One * 0.5f, rise).X > 0) continue;
                visited.Add(next);
                queue.Enqueue(next);
            }
        }
        return sum / visited.Count;
    }
}
