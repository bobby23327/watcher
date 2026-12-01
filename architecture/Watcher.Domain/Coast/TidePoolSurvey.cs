using System;

namespace Watcher.Domain.Coast;

public sealed class TidePoolSurvey
{
    private readonly float[] _terrain, _barrier;
    private readonly bool[] _isPit;
    private readonly int[] _ascendingSills;

    internal ReadOnlySpan<float> Terrain => _terrain;
    internal ReadOnlySpan<float> Barrier => _barrier;
    internal ReadOnlySpan<bool> IsPit => _isPit;
    internal ReadOnlySpan<int> AscendingSills => _ascendingSills;

    public TidePoolSurvey(float[] terrain, float[] barrier, float[] pitDepth)
    {
        Validate(terrain, barrier, pitDepth);
        _terrain = (float[])terrain.Clone();
        _barrier = (float[])barrier.Clone();
        _isPit = Array.ConvertAll(pitDepth, depth => depth > 0);
        _ascendingSills = SortBySill(_barrier);
    }

    private static int[] SortBySill(float[] barrier)
    {
        var cells = new int[barrier.Length];
        for (int i = 0; i < cells.Length; i++) cells[i] = i;
        Array.Sort((float[])barrier.Clone(), cells);
        return cells;
    }

    private static void Validate(float[] terrain, float[] barrier, float[] pitDepth)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(barrier);
        ArgumentNullException.ThrowIfNull(pitDepth);
        if (terrain.Length == 0 || terrain.Length != barrier.Length || terrain.Length != pitDepth.Length)
            throw new ArgumentException("Terrain, barrier and capacity must cover the same nonempty grid.");
        for (int i = 0; i < terrain.Length; i++)
        {
            if (!float.IsFinite(terrain[i])) throw new ArgumentOutOfRangeException(nameof(terrain));
            if (!float.IsFinite(barrier[i]) || barrier[i] < terrain[i]) throw new ArgumentOutOfRangeException(nameof(barrier));
            if (!float.IsFinite(pitDepth[i]) || pitDepth[i] < 0) throw new ArgumentOutOfRangeException(nameof(pitDepth));
        }
    }
}
