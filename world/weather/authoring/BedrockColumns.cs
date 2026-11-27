using System.Collections.Generic;

// The sea surface selects the floor below an arch even when the same vertical ray also crosses its roof.
internal sealed class BedrockColumns(int cells)
{
    private readonly record struct Crossing(float Height, int Direction);
    private readonly List<Crossing>[] _crossings = new List<Crossing>[cells];
    private const float CoincidentM = 0.0001f;

    internal void Record(int index, float height, int facing)
    {
        (_crossings[index] ??= new List<Crossing>(4)).Add(new(height, facing));
    }

    internal void Resolve(float[] depths, bool[] rock)
    {
        for (int i = 0; i < _crossings.Length; i++)
        {
            var hits = _crossings[i];
            if (hits == null) continue;
            float depth = -Floor(hits);
            if (depth >= depths[i]) continue;
            (depths[i], rock[i]) = (depth, true);
        }
    }

    private static float Floor(List<Crossing> hits)
    {
        hits.Sort((a, b) => a.Height.CompareTo(b.Height));
        float floor = float.NegativeInfinity;
        int inside = 0;
        for (int i = 0; i < hits.Count;)
        {
            float y = hits[i].Height;
            if (y > 0 && inside == 0) break;
            int previous = inside;
            do { inside -= hits[i++].Direction; }
            while (i < hits.Count && hits[i].Height - y < CoincidentM);
            if (previous > 0 && inside <= 0) floor = y;
        }
        return floor;
    }
}
