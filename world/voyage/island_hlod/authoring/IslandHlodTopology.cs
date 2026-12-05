#if TOOLS
using Godot;
using System.Collections.Generic;
using System.Linq;

internal sealed class IslandHlodTopology
{
    private readonly int[] _positions;
    private readonly Dictionary<(int A, int B), (int Forward, int Reverse)> _seams;
    internal bool IsClosed => _seams.Count == 0;

    internal IslandHlodTopology(IslandHlodVertex[] vertices, int[] indices)
    {
        var welded = new Dictionary<Vector3, int>();
        _positions = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 position = vertices[i].Position;
            welded.TryAdd(position, welded.Count);
            _positions[i] = welded[position];
        }
        _seams = FindSeams(indices);
    }

    internal bool Matches(int[] indices)
    {
        var candidate = FindSeams(indices);
        return candidate.Count == _seams.Count &&
            candidate.All(edge => _seams.TryGetValue(edge.Key, out var count) && count == edge.Value);
    }

    internal int[] RemoveOppositeFaces(int[] indices)
    {
        var unmatched = new Dictionary<(int, int, int), int>();
        var removed = new HashSet<int>();
        for (int first = 0; first < indices.Length; first += 3)
        {
            int a = _positions[indices[first]], b = _positions[indices[first + 1]], c = _positions[indices[first + 2]];
            if (a == b || b == c || c == a) continue;
            var face = RotateFace(a, b, c);
            var opposite = (face.A, face.C, face.B);
            if (unmatched.Remove(opposite, out int previous))
            {
                removed.Add(previous);
                removed.Add(first / 3);
            }
            else unmatched.TryAdd(face, first / 3);
        }
        if (removed.Count == 0) return null;
        var remaining = indices.Where((_, index) => !removed.Contains(index / 3)).ToArray();
        return remaining.Length > 0 && FindSeams(remaining).Count == 0 ? remaining : null;
    }

    private static (int A, int B, int C) RotateFace(int a, int b, int c)
    {
        if (b < a && b < c) return (b, c, a);
        return c < a ? (c, a, b) : (a, b, c);
    }

    private Dictionary<(int, int), (int, int)> FindSeams(int[] indices)
    {
        var edges = new Dictionary<(int, int), (int Forward, int Reverse)>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = _positions[indices[i]], b = _positions[indices[i + 1]], c = _positions[indices[i + 2]];
            if (a == b || b == c || c == a) continue;
            Count(a, b);
            Count(b, c);
            Count(c, a);
        }
        foreach (var (edge, count) in edges)
            if (count == (1, 1)) edges.Remove(edge);
        return edges;

        void Count(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            var (forward, reverse) = edges.GetValueOrDefault(key);
            edges[key] = a < b ? (forward + 1, reverse) : (forward, reverse + 1);
        }
    }
}
#endif
