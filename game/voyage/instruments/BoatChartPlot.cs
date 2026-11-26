using Godot;
using System;

public partial class BoatChartPlot : Control
{
    private const float GridStepMeters = 250;
    private const float BoatLengthPixels = 7;
    private static readonly Color Water = new(0.035f, 0.115f, 0.145f);
    private static readonly Color Grid = new(0.090f, 0.204f, 0.232f);
    private static readonly Color Coast = new(0.61f, 0.77f, 0.69f);
    private static readonly Color Frame = new(0.41f, 0.57f, 0.59f);
    private static readonly Color Limit = new(0.44f, 0.71f, 0.81f);
    private static readonly Color Boat = new(1.0f, 0.75f, 0.33f);
    private static readonly Color Dock = new(0.63f, 0.92f, 0.91f);
    private BoatChartGeometry _map;
    private Vector2[][] _paths;
    private Rect2 _visibleSea;
    private Rect2 _detailSea;
    private Rect2 _seaLimit;
    private Vector2 _boat;
    private float _yaw;
    private bool _detailed;

    internal void Configure(BoatChartGeometry map, Rect2 seaLimit, Vector2 size, bool detailed)
    {
        _map = map;
        _seaLimit = seaLimit;
        _detailed = detailed;
        Size = size;
        _paths = Array.ConvertAll(map.Shores, shore => new Vector2[shore.Closed.Length]);
    }

    internal void UpdateView(Rect2 visibleSea, Rect2 detailSea, Vector2 boat, float yaw)
    {
        _visibleSea = visibleSea;
        _detailSea = detailSea;
        _boat = boat;
        _yaw = yaw;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_map == null) return;
        DrawRect(new Rect2(Vector2.Zero, Size), Water);
        if (_detailed) DrawGrid();
        DrawShores();
        DrawBerths();
        if (_detailed) DrawBoat();
        else DrawOverview();
        DrawRect(new Rect2(Vector2.One * 0.5f, Size - Vector2.One), Frame, false, 1);
        DrawLimit();
    }

    private void DrawGrid()
    {
        float startX = Mathf.Ceil(_visibleSea.Position.X / GridStepMeters) * GridStepMeters;
        float startY = Mathf.Ceil(_visibleSea.Position.Y / GridStepMeters) * GridStepMeters;
        for (float x = startX; x < _visibleSea.End.X; x += GridStepMeters)
        {
            float column = Project(new Vector2(x, 0)).X;
            DrawLine(new Vector2(column, 0), new Vector2(column, Size.Y), Grid);
        }
        for (float y = startY; y < _visibleSea.End.Y; y += GridStepMeters)
        {
            float row = Project(new Vector2(0, y)).Y;
            DrawLine(new Vector2(0, row), new Vector2(Size.X, row), Grid);
        }
    }

    private void DrawShores()
    {
        for (int i = 0; i < _map.Shores.Length; i++)
        {
            var shore = _map.Shores[i];
            if (!_visibleSea.Intersects(shore.Bounds)) continue;
            var pixels = _paths[i];
            for (int j = 0; j < pixels.Length; j++) pixels[j] = Project(shore.Closed[j]);
            DrawPolyline(pixels, Coast, _detailed ? 1.5f : 1, antialiased: _detailed);
        }
    }

    private void DrawBerths()
    {
        float side = _detailed ? 4 : 2;
        var size = Vector2.One * side;
        foreach (var berth in _map.Berths)
        {
            if (!_visibleSea.HasPoint(berth)) continue;
            DrawRect(new Rect2(Project(berth) - size * 0.5f, size), Dock);
        }
    }

    private void DrawBoat()
    {
        var center = Project(_boat);
        var nose = Vector2.Up.Rotated(-_yaw) * BoatLengthPixels;
        var wing = nose.Orthogonal() * 0.54f;
        var stern = center - nose * 0.4f;
        DrawLine(center + nose, stern + wing, Boat, 2, true);
        DrawLine(center + nose, stern - wing, Boat, 2, true);
        DrawLine(stern - wing, stern + wing, Boat, 1.5f, true);
    }

    private void DrawOverview()
    {
        var start = Project(_detailSea.Position);
        DrawRect(new Rect2(start, Project(_detailSea.End) - start), Frame, false, 1);
        DrawCircle(Project(_boat), 2, Boat, antialiased: true);
    }

    private void DrawLimit()
    {
        const float Edge = 1.5f;
        if (Mathf.IsEqualApprox(_seaLimit.Position.X, _visibleSea.Position.X))
            DrawLine(new Vector2(Edge, 0), new Vector2(Edge, Size.Y), Limit, Edge);
        if (Mathf.IsEqualApprox(_seaLimit.End.X, _visibleSea.End.X))
            DrawLine(new Vector2(Size.X - Edge, 0), new Vector2(Size.X - Edge, Size.Y), Limit, Edge);
        if (Mathf.IsEqualApprox(_seaLimit.Position.Y, _visibleSea.Position.Y))
            DrawLine(new Vector2(0, Edge), new Vector2(Size.X, Edge), Limit, Edge);
        if (Mathf.IsEqualApprox(_seaLimit.End.Y, _visibleSea.End.Y))
            DrawLine(new Vector2(0, Size.Y - Edge), new Vector2(Size.X, Size.Y - Edge), Limit, Edge);
    }

    private Vector2 Project(Vector2 position) => (position - _visibleSea.Position) / _visibleSea.Size * Size;
}
