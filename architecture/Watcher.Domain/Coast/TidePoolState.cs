using System;

namespace Watcher.Domain.Coast;

public sealed class TidePoolState
{
    public const float DryFilmDepthMeters = 0.005f;
    private readonly TidePoolSurvey _survey;
    private readonly int[] _drainingCells, _changedCells;
    private int _connectedCount, _drainingCount, _changedCount;
    private readonly float _drainRate;
    private readonly float _dryRate;
    public float[] Levels { get; }
    public float[] Wetness { get; }
    public ReadOnlySpan<int> ChangedCells => _changedCells.AsSpan(0, _changedCount);

    public TidePoolState(float[] terrain, float[] barrier, float[] pitDepth, float initialReach,
        float drainRate, float dryRate) : this(new TidePoolSurvey(terrain, barrier, pitDepth), initialReach, drainRate, dryRate) { }

    public TidePoolState(TidePoolSurvey survey, float initialReach, float drainRate, float dryRate)
    {
        ArgumentNullException.ThrowIfNull(survey);
        if (!float.IsFinite(initialReach)) throw new ArgumentOutOfRangeException(nameof(initialReach));
        if (!float.IsFinite(drainRate) || drainRate < 0) throw new ArgumentOutOfRangeException(nameof(drainRate));
        if (!float.IsFinite(dryRate) || dryRate < 0) throw new ArgumentOutOfRangeException(nameof(dryRate));
        _survey = survey;
        _drainRate = drainRate;
        _dryRate = dryRate;
        Levels = survey.Terrain.ToArray();
        Wetness = new float[Levels.Length];
        _drainingCells = new int[Levels.Length];
        _changedCells = new int[Levels.Length];
        Step(initialReach, 0);
    }

    public bool TryGetIsolatedLevel(int cell, float reach, out float level)
    {
        if ((uint)cell >= (uint)Levels.Length) throw new ArgumentOutOfRangeException(nameof(cell));
        if (!float.IsFinite(reach)) throw new ArgumentOutOfRangeException(nameof(reach));
        bool isolated = _survey.IsPit[cell] && reach <= _survey.Barrier[cell];
        level = isolated ? Levels[cell] : default;
        return isolated;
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
        var sills = _survey.AscendingSills;
        var barrier = _survey.Barrier;
        while (_connectedCount < sills.Length && barrier[sills[_connectedCount]] <= reach)
        {
            int cell = sills[_connectedCount++];
            if (Flood(cell)) _changedCells[_changedCount++] = cell;
        }
        while (_connectedCount > 0 && barrier[sills[_connectedCount - 1]] > reach)
            _drainingCells[_drainingCount++] = sills[--_connectedCount];
    }

    private void DrainExposedCells(float reach, float elapsed)
    {
        // Keep the active prefix dense; a reflooded cell must leave it even on a paused tide seek.
        for (int slot = _drainingCount - 1; slot >= 0; slot--)
        {
            int cell = _drainingCells[slot];
            if (_survey.Barrier[cell] > reach)
            {
                if (elapsed > 0 && Drain(cell, elapsed)) _changedCells[_changedCount++] = cell;
                if (Wetness[cell] > 0 || Levels[cell] > _survey.Terrain[cell]) continue;
            }
            _drainingCells[slot] = _drainingCells[--_drainingCount];
        }
    }

    private bool Flood(int cell)
    {
        float level = _survey.IsPit[cell] ? _survey.Barrier[cell] : _survey.Terrain[cell];
        bool changed = Levels[cell] != level || Wetness[cell] != 1;
        Levels[cell] = level;
        Wetness[cell] = 1;
        return changed;
    }

    private bool Drain(int cell, float elapsed)
    {
        float level = Levels[cell];
        float wetness = Wetness[cell];
        float bed = _survey.Terrain[cell];
        float column = level - bed;
        // Only the time after the last water film is exposed counts toward drying the sand.
        float submergedSeconds = column <= DryFilmDepthMeters ? 0 :
            _drainRate > 0 ? (column - DryFilmDepthMeters) / _drainRate : float.PositiveInfinity;
        Levels[cell] = Math.Max(bed, level - _drainRate * elapsed);
        Wetness[cell] = Math.Max(0, wetness - _dryRate * Math.Max(0, elapsed - submergedSeconds));
        return Levels[cell] != level || Wetness[cell] != wetness;
    }
}
