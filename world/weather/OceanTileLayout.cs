using Godot;
using System;

internal sealed class OceanTileLayout
{
    internal const int TileCells = 4;
    internal const int LevelCount = 12;
    internal const int TileCount = 1884;
    internal const int TriangleCount = TileCount * TileCells * TileCells * 2;
    internal const float BasePitch = OceanSurfaceGrid.MinimumCellMeters;
    private const int CenterStride = 2 * TileCells;
    private const float TransitionStartRatio = 0.70f;
    private static readonly int[] HalfWidths = [40, 40, 32, 32, 24, 24, 24, 24, 24, 24, 24, 24];
    private readonly Rect2I[] _windows = new Rect2I[LevelCount];
    private bool _initialized;
    internal Vector2 Eye { get; private set; }
    internal Rect2I Coverage => _windows[^1];

    // Cell coordinates are expressed in the base lattice, even at coarser levels.
    internal readonly record struct Cell(Vector2I Index, int Level)
    {
        internal int Stride => 1 << Level;
        internal Cell At(Vector2I offset) => new(Index + offset * Stride, Level);
    }

    internal bool Update(Vector2 eye)
    {
        if (!eye.IsFinite()) throw new ArgumentOutOfRangeException(nameof(eye));
        Eye = eye;
        bool changed = !_initialized;
        for (int level = 0; level < LevelCount; level++)
        {
            var window = WindowAt(eye, level);
            changed |= _windows[level] != window;
            _windows[level] = window;
        }
        _initialized = true;
        return changed;
    }

    private static Rect2I WindowAt(Vector2 eye, int level)
    {
        int stride = 1 << level;
        var anchor = (Vector2I)(eye / (CenterStride * Pitch(level)) + Vector2.One * 0.5f).Floor();
        var half = Vector2I.One * (HalfWidths[level] * stride);
        return new(anchor * (CenterStride * stride) - half, half * 2);
    }

    internal Rect2I Window(int level) => _windows[level];
    internal static float Pitch(int level) => (1 << level) * BasePitch;
    internal static Vector2 Position(Vector2I index) => (Vector2)index * BasePitch;

    internal static Vector2 MorphRange(int level)
    {
        if ((uint)level >= LevelCount - 1) throw new ArgumentOutOfRangeException(nameof(level));
        float end = (HalfWidths[level] - TileCells) * Pitch(level);
        // Leave the shared border wholly at the finer level's parent, even at the furthest snap.
        float innerEdge = level > 0 ? (HalfWidths[level - 1] + TileCells) * Pitch(level - 1) : 0f;
        return new(Mathf.Max(TransitionStartRatio * end, innerEdge), end);
    }

    internal static Vector2[] MorphRanges()
    {
        var ranges = new Vector2[LevelCount - 1];
        for (int level = 0; level < ranges.Length; level++) ranges[level] = MorphRange(level);
        return ranges;
    }

    internal float MorphWeight(Vector2 source, int level)
    {
        if (level == LevelCount - 1) return 0f;
        var relative = (source - Eye).Abs();
        var band = MorphRange(level);
        return Mathf.SmoothStep(band.X, band.Y, Mathf.Max(relative.X, relative.Y));
    }

    internal static (Vector2I First, Vector2I Second) ParentSamples(Cell vertex)
    {
        var sample = vertex.Index / vertex.Stride;
        int oddX = sample.X & 1, oddZ = sample.Y & 1;
        var diagonal = new Vector2I(oddX, oddX != 0 ? -oddZ : oddZ) * vertex.Stride;
        return (vertex.Index - diagonal, vertex.Index + diagonal);
    }

    internal bool Contains(Vector2 point) => Coverage.HasPoint(BaseCell(point));
    internal bool TryGetCell(Vector2 point, out Cell cell) => TryGetCell(BaseCell(point), out cell);

    private bool TryGetCell(Vector2I index, out Cell cell)
    {
        for (int level = 0; level < LevelCount; level++)
        {
            if (!_windows[level].HasPoint(index)) continue;
            // Power-of-two alignment floors signed coordinates, including the western/southern quadrants.
            int mask = -(1 << level);
            cell = new(new(index.X & mask, index.Y & mask), level);
            return true;
        }
        cell = default;
        return false;
    }

    internal bool TryStep(Cell cell, Vector2I direction, Vector2 point, out Cell adjacent)
    {
        var limit = cell.Index + Vector2I.One * (cell.Stride - 1);
        var index = BaseCell(point).Clamp(cell.Index, limit);
        if (direction.X != 0) index.X = direction.X > 0 ? limit.X + 1 : cell.Index.X - 1;
        else index.Y = direction.Y > 0 ? limit.Y + 1 : cell.Index.Y - 1;
        return TryGetCell(index, out adjacent);
    }

    private static Vector2I BaseCell(Vector2 point) => (Vector2I)(point / BasePitch).Floor();
}
