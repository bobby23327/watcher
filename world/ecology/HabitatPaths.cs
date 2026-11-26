using Godot;
using System;
using System.Collections.Generic;

// Project the walkable tops into the same local survey as the deposits. Distance to either edge survives bends and stair landings.
internal sealed class HabitatPaths
{
    private const float TreadNormalY = 0.64f;
    private readonly CoastSurveyGrid _grid;
    private readonly float[] _clearance;

    public HabitatPaths(CoastSurveyGrid grid, List<(HabitatHost Host, DetailFace Face)> faces, bool stationRegions)
    {
        _grid = grid;
        _clearance = new float[grid.Size.X * grid.Size.Y];
        foreach (var (host, face) in faces)
            if (host == HabitatHost.Walkway && face.Normal.Y >= TreadNormalY) Stamp(face);
        if (stationRegions) StampStationRegions();
        Sweep(1);
        Sweep(-1);
    }

    public float Wear(int x, int z)
    {
        float edgeMeters = _clearance[z * _grid.Size.X + x] * _grid.CellMeters;
        return Mathf.SmoothStep(_grid.CellMeters * 0.65f, 0.83f + _grid.CellMeters * 0.5f, edgeMeters);
    }

    private void StampStationRegions()
    {
        var bounds = _grid.Bounds;
        for (int z = 0; z < _grid.Size.Y; z++)
        for (int x = 0; x < _grid.Size.X; x++)
        {
            var point = bounds.Position + new Vector2(x + 0.5f, z + 0.5f) * _grid.CellMeters;
            if (IslandRegions.ReservedGround(point))
                _clearance[z * _grid.Size.X + x] = float.PositiveInfinity;
        }
    }

    private void Stamp(DetailFace face)
    {
        Vector2 Cell(Vector3 p) => (SiteLayout.Horizontal(p) - _grid.Bounds.Position) / _grid.CellMeters - Vector2.One * 0.5f;
        var a = Cell(face.A); var b = Cell(face.B); var c = Cell(face.C);
        var min = ((Vector2I)a.Min(b).Min(c).Ceil()).Max(Vector2I.Zero);
        var max = ((Vector2I)a.Max(b).Max(c).Floor()).Min(_grid.Size - Vector2I.One);
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
            if (Geometry2D.PointIsInsideTriangle(new(x, y), a, b, c))
                _clearance[y * _grid.Size.X + x] = float.PositiveInfinity;
    }

    private void Sweep(int direction)
    {
        int width = _grid.Size.X, height = _grid.Size.Y;
        for (int v = 1; v < height - 1; v++)
        for (int u = 1; u < width - 1; u++)
        {
            int y = direction == 1 ? v : height - 1 - v;
            int x = direction == 1 ? u : width - 1 - u;
            int i = y * width + x, row = i - direction * width;
            float axis = Math.Min(_clearance[row], _clearance[i - direction]) + 1;
            float diagonal = Math.Min(_clearance[row - 1], _clearance[row + 1]) + Mathf.Sqrt(2);
            _clearance[i] = Math.Min(_clearance[i], Math.Min(axis, diagonal));
        }
    }
}
