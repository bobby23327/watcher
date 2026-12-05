using Godot;
using System;
using System.Collections.Generic;

internal sealed class GullOffshoreClearance
{
    private const float SurveyExtension = 96;
    private const float Ceiling = 112;
    private const float MinimumFlightHeight = 5;
    private const int MaxCachedCells = 256, MaxCellsPerSweep = 12;
    private const ulong OccupiedRetestSteps = 60;
    private const float CellOverlapMeters = 0.05f;
    private static readonly Vector3 CellSize = new(20, 10, 20);
    private enum Side { West, East, North, South }
    private enum Clearance { Unknown, Empty, Occupied }
    private readonly Vector2 _survey, _outer;
    private readonly PhysicsShapeQueryParameters3D[] _columns;
    private readonly Vector3[] _centres;
    private readonly Clearance[] _results;
    private readonly Dictionary<Vector3I, bool> _cellClearance = new(MaxCachedCells);
    private readonly Dictionary<Vector3I, ulong> _occupiedCells = new(MaxCachedCells);
    private readonly PhysicsShapeQueryParameters3D _cell = new()
    {
        Shape = new BoxShape3D { Size = CellSize + Vector3.One * (2 * CellOverlapMeters) }
    };
    private Transform3D _coast;
    private ulong _step;

    internal GullOffshoreClearance(Vector2 halfExtents)
    {
        _survey = halfExtents;
        _outer = halfExtents + Vector2.One * SurveyExtension;
        float x = (_survey.X + _outer.X) * 0.5f, z = (_survey.Y + _outer.Y) * 0.5f;
        _centres = new[] { new Vector3(-x, Ceiling / 2, 0), new Vector3(x, Ceiling / 2, 0),
            new Vector3(0, Ceiling / 2, -z), new Vector3(0, Ceiling / 2, z) };
        _columns = new[] { Column(SurveyExtension, _outer.Y * 2), Column(SurveyExtension, _outer.Y * 2),
            Column(_outer.X * 2, SurveyExtension), Column(_outer.X * 2, SurveyExtension) };
        _results = new Clearance[_columns.Length];
    }

    private static PhysicsShapeQueryParameters3D Column(float width, float depth) =>
        new() { Shape = new BoxShape3D { Size = new Vector3(width, Ceiling, depth) } };

    internal void BeginFrame(Transform3D coast)
    {
        _coast = coast;
        _step++;
        Array.Clear(_results);
        _cellClearance.Clear();
    }

    internal bool Clears(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, float padding)
    {
        if (Mathf.Min(from.Y, to.Y) < MinimumFlightHeight || Mathf.Max(from.Y, to.Y) + padding >= Ceiling) return false;
        float left = Mathf.Min(from.X, to.X) - padding, right = Mathf.Max(from.X, to.X) + padding;
        float top = Mathf.Min(from.Z, to.Z) - padding, bottom = Mathf.Max(from.Z, to.Z) + padding;
        if (left < -_outer.X || right > _outer.X || top < -_outer.Y || bottom > _outer.Y) return false;
        return right < -_survey.X && Empty(space, Side.West) || left > _survey.X && Empty(space, Side.East) ||
            bottom < -_survey.Y && Empty(space, Side.North) || top > _survey.Y && Empty(space, Side.South);
    }

    private bool Empty(PhysicsDirectSpaceState3D space, Side side)
    {
        int index = (int)side;
        if (_results[index] != Clearance.Unknown) return _results[index] == Clearance.Empty;
        // One broad overlap covers all substeps in this physics frame outside the authored terrain survey.
        var query = _columns[index];
        query.Transform = _coast * new Transform3D(Basis.Identity, _centres[index]);
        using var overlaps = (Godot.Collections.Array)space.IntersectShape(query, 1);
        _results[index] = overlaps.Count == 0 ? Clearance.Empty : Clearance.Occupied;
        return _results[index] == Clearance.Empty;
    }

    internal bool ClearsCells(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, float padding)
    {
        var low = from.Min(to) - Vector3.One * padding;
        if (low.Y < MinimumFlightHeight) return false;
        var high = from.Max(to) + Vector3.One * padding;
        var min = (Vector3I)(low / CellSize).Floor();
        var max = (Vector3I)(high / CellSize).Floor();
        var span = max - min + Vector3I.One;
        if (span.X * span.Y * span.Z > MaxCellsPerSweep) return false;
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Z; z <= max.Z; z++)
            if (!EmptyCell(space, new(x, y, z))) return false;
        return true;
    }

    private bool EmptyCell(PhysicsDirectSpaceState3D space, Vector3I cell)
    {
        if (_cellClearance.TryGetValue(cell, out bool clear)) return clear;
        if (_cellClearance.Count >= MaxCachedCells) return false;
        bool surveyed = _occupiedCells.TryGetValue(cell, out ulong retest);
        // A recent overlap only selects the exact sweep. Empty results expire every physics step.
        if (surveyed && _step < retest) return false;
        // Every cell touched by the padded sweep must be clear in the same physics step.
        var center = ((Vector3)cell + Vector3.One * 0.5f) * CellSize;
        _cell.Transform = _coast * new Transform3D(Basis.Identity, center);
        using var overlaps = (Godot.Collections.Array)space.IntersectShape(_cell, 1);
        clear = overlaps.Count == 0;
        if (!clear && (surveyed || _occupiedCells.Count < MaxCachedCells)) _occupiedCells[cell] = _step + OccupiedRetestSteps;
        _cellClearance.Add(cell, clear);
        return clear;
    }
}
