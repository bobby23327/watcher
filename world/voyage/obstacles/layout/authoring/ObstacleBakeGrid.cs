#if TOOLS
using Godot;
using System.Collections.Generic;

internal readonly record struct ObstacleBakeGrid(Rect2 Bounds, float CellMeters)
{
    internal Vector2I Cell(Vector2 point) => new(
        Mathf.FloorToInt((point.X - Bounds.Position.X) / CellMeters),
        Mathf.FloorToInt((point.Y - Bounds.Position.Y) / CellMeters));

    internal IEnumerable<Rect2> Cells()
    {
        int columns = Mathf.CeilToInt(Bounds.Size.X / CellMeters);
        int rows = Mathf.CeilToInt(Bounds.Size.Y / CellMeters);
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
            yield return Bounds.Intersection(new Rect2(Bounds.Position + new Vector2(x, y) * CellMeters,
                Vector2.One * CellMeters));
    }
}

internal struct ObstacleBakeRandom(uint seed)
{
    private uint _state = seed;

    internal uint Next()
    {
        _state = unchecked(_state + 0x9e3779b9U);
        return Mix(_state);
    }

    internal float Between(float start, float end) =>
        Mathf.Lerp(start, end, (Next() >> 8) * (1f / (1U << 24)));

    private static uint Mix(uint value)
    {
        value = unchecked((value ^ (value >> 16)) * 0x21f0aaadU);
        value = unchecked((value ^ (value >> 15)) * 0x735a2d97U);
        return value ^ (value >> 15);
    }

    internal static int FeatureSeed(int layoutSeed, VoyageObstacle obstacle)
    {
        uint identity = (uint)obstacle.Kind << 12 | (uint)obstacle.Variant;
        return (int)(Mix(Mix((uint)layoutSeed) ^ identity) & int.MaxValue);
    }
}
#endif
