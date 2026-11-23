using Godot;
using System.Collections.Generic;

public sealed class BasaltJoints
{
    private const float JointDepth = 0.12f;
    private const float BuriedWidth = 0.85f;
    private static readonly Color InnerStone = new(0.50f, 0.50f, 0.50f);
    private static readonly Vector2I[] Corners = [new(0,-2), new(1,-1), new(1,1), new(0,2), new(-1,1), new(-1,-1)];
    private static readonly Vector2I[] Adjacent = [new(1,-1), new(1,0), new(0,1), new(-1,1), new(-1,0), new(0,-1)];
    private readonly Dictionary<Vector2I, Column> _columns = [];
    private readonly Dictionary<Vector2I, float> _lowestCrown = [];
    private sealed record Column(Vector2 Site, Vector2[] Outline, Vector2I[] Keys);

    public void Add(Vector2I cell, Vector2 site, Vector2[] outline, Vector3[] crown)
    {
        var centre = new Vector2I(2 * cell.X + cell.Y, 3 * cell.Y);
        var keys = new Vector2I[Corners.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = centre + Corners[i];
            float previous = _lowestCrown.GetValueOrDefault(keys[i], float.PositiveInfinity);
            _lowestCrown[keys[i]] = Mathf.Min(previous, crown[i].Y);
        }
        _columns.Add(cell, new Column(site, outline, keys));
    }

    public void CloseInterior(MeshBuilder visible, MeshBuilder solid)
    {
        foreach (var (cell, column) in _columns)
        for (int i = 0; i < Corners.Length; i++)
        {
            if (!_columns.ContainsKey(cell + Adjacent[i])) continue;
            int j = (i + 1) % Corners.Length;
            var a = JointPoint(column, i, BuriedWidth, 0.0f);
            var b = JointPoint(column, j, BuriedWidth, 0.0f);
            var seamA = JointPoint(column, i, 1.0f, JointDepth);
            var seamB = JointPoint(column, j, 1.0f, JointDepth);
            visible.Quad(a, b, seamB, seamA, InnerStone);
            solid.Quad(a, b, seamB, seamA, Colors.White);
        }
    }

    private Vector3 JointPoint(Column column, int corner, float extent, float depth)
    {
        var xz = column.Site.Lerp(column.Outline[corner], extent);
        float y = _lowestCrown[column.Keys[corner]] - JointDepth - depth;
        return new Vector3(xz.X, y, xz.Y);
    }
}
