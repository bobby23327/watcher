using System;

namespace Watcher.Domain.Coast;

public sealed class TidePoolState
{
    public const float DryFilmDepthMeters = 0.005f;
    private readonly float[] _terrain;
    private readonly float[] _barrier;
    private readonly bool[] _isPit;
    private readonly int[] _ascendingSills, _drainingCells, _changedCells;
    private int _connectedCount, _drainingCount, _changedCount;
    private readonly float _drainRate;
    private readonly float _dryRate;
    public float[] Levels { get; }
    public float[] Wetness { get; }
    public ReadOnlySpan<int> ChangedCells => _changedCells.AsSpan(0, _changedCount);

    public TidePoolState(float[] terrain, float[] barrier, float[] pitDepth, float initialReach,
        float drainRate, float dryRate)
    {
        ValidateSurvey(terrain, barrier, pitDepth);
        if (!float.IsFinite(initialReach)) throw new ArgumentOutOfRangeException(nameof(initialReach));
        if (!float.IsFinite(drainRate) || drainRate < 0) throw new ArgumentOutOfRangeException(nameof(drainRate));
        if (!float.IsFinite(dryRate) || dryRate < 0) throw new ArgumentOutOfRangeException(nameof(dryRate));
        _terrain = (float[])terrain.Clone();
        _barrier = (float[])barrier.Clone();
        _isPit = Array.ConvertAll(pitDepth, depth => depth > 0);
        _drainRate = drainRate;
        _dryRate = dryRate;
        Levels = (float[])terrain.Clone();
        Wetness = new float[terrain.Length];
        _ascendingSills = SortBySill(_barrier);
        _drainingCells = new int[terrain.Length];
        _changedCells = new int[terrain.Length];
        Step(initialReach, 0);
    }

    public bool TryGetIsolatedLevel(int cell, float reach, out float level)
    {
        if ((uint)cell >= (uint)_barrier.Length) throw new ArgumentOutOfRangeException(nameof(cell));
        if (!float.IsFinite(reach)) throw new ArgumentOutOfRangeException(nameof(reach));
        bool isolated = _isPit[cell] && reach <= _barrier[cell];
        level = isolated ? Levels[cell] : default;
        return isolated;
    }

    private static int[] SortBySill(float[] barrier)
    {
        var cells = new int[barrier.Length];
        for (int i = 0; i < cells.Length; i++) cells[i] = i;
        Array.Sort((float[])barrier.Clone(), cells);
        return cells;
    }

    private static void ValidateSurvey(float[] terrain, float[] barrier, float[] pitDepth)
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

    public bool Step(float reach, float elapsedSimulationSeconds)
    {
        if (!float.IsFinite(reach)) throw new ArgumentOutOfRangeException(nameof(reach));
        if (!float.IsFinite(elapsedSimulationSeconds) || elapsedSimulationSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSimulationSeconds));
        _changedCount = 0;
        CrossSills(reach);
        DrainExposedCells(reach, elapsedSimulationSeconds);
        return _changedCount > 0;
    }

    private void CrossSills(float reach)
    {
        while (_connectedCount < _ascendingSills.Length && _barrier[_ascendingSills[_connectedCount]] <= reach)
        {
            int cell = _ascendingSills[_connectedCount++];
            if (Flood(cell)) _changedCells[_changedCount++] = cell;
        }
        while (_connectedCount > 0 && _barrier[_ascendingSills[_connectedCount - 1]] > reach)
            _drainingCells[_drainingCount++] = _ascendingSills[--_connectedCount];
    }

    private void DrainExposedCells(float reach, float elapsed)
    {
        // Keep the active prefix dense; a reflooded cell must leave it even on a paused tide seek.
        for (int slot = _drainingCount - 1; slot >= 0; slot--)
        {
            int cell = _drainingCells[slot];
            if (_barrier[cell] > reach)
            {
                if (elapsed > 0 && Drain(cell, elapsed)) _changedCells[_changedCount++] = cell;
                if (Wetness[cell] > 0 || Levels[cell] > _terrain[cell]) continue;
            }
            _drainingCells[slot] = _drainingCells[--_drainingCount];
        }
    }

    private bool Flood(int cell)
    {
        float level = _isPit[cell] ? _barrier[cell] : _terrain[cell];
        bool changed = Levels[cell] != level || Wetness[cell] != 1;
        Levels[cell] = level;
        Wetness[cell] = 1;
        return changed;
    }

    private bool Drain(int cell, float elapsed)
    {
        float level = Levels[cell];
        float wetness = Wetness[cell];
        float bed = _terrain[cell];
        float column = level - bed;
        // Only the time after the last water film is exposed counts toward drying the sand.
        float submergedSeconds = column <= DryFilmDepthMeters ? 0 :
            _drainRate > 0 ? (column - DryFilmDepthMeters) / _drainRate : float.PositiveInfinity;
        Levels[cell] = Math.Max(bed, level - _drainRate * elapsed);
        Wetness[cell] = Math.Max(0, wetness - _dryRate * Math.Max(0, elapsed - submergedSeconds));
        return Levels[cell] != level || Wetness[cell] != wetness;
    }
}
