using Godot;
using System;

public partial class BoatChartDisplay : Control
{
    private const float DetailWidthMeters = 2_600;
    private const float DetailBerthMarginMeters = 72;
    private static readonly Vector2 DetailSize = new(264, 174);
    private static readonly Vector2 OverviewSize = new(92, 92);
    private static readonly Color PanelColor = new(0.021f, 0.038f, 0.046f);
    private static readonly Color TextColor = new(0.67f, 0.80f, 0.81f);
    private static readonly Color HeadingColor = new(0.95f, 0.76f, 0.45f);
    private BoatChartPlot _detail;
    private BoatChartPlot _overview;
    private BoatChartGeometry _map;
    private Rect2 _bounds;
    private float _heading;

    internal void Configure(Rect2 bounds, Vector2[][] shorelines, Vector2[] berths)
    {
        if (!bounds.Position.IsFinite() || !bounds.Size.IsFinite() || !bounds.End.IsFinite() ||
            bounds.Size.X <= 0 || bounds.Size.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(bounds));
        _bounds = bounds;
        _map = new BoatChartGeometry(shorelines, berths);
        _detail = AddPlot("DetailChart", new Vector2(8, 32), DetailSize, detailed: true);
        _overview = AddPlot("OverviewChart", new Vector2(283, 54), OverviewSize, detailed: false);
        UpdateBoat(bounds.GetCenter(), 0);
    }

    internal void UpdateBoat(Vector2 location, float yaw)
    {
        var detail = DetailBounds(location);
        _heading = Mathf.PosMod(-Mathf.RadToDeg(Mathf.Wrap(yaw, -Mathf.Pi, Mathf.Pi)), 360);
        _detail.UpdateView(detail, detail, location, yaw);
        _overview.UpdateView(_bounds, detail, location, yaw);
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, new Vector2(384, 216)), PanelColor);
        DrawText("COAST CHART", 9, 21, 17, TextColor);
        DrawText("N ↑", 237, 21, 15, TextColor);
        DrawText("SEA AREA", 283, 45, 14, TextColor);
        DrawText("HEADING", 283, 169, 13, TextColor);
        DrawText($"{Mathf.RoundToInt(_heading) % 360:000}°", 282, 197, 27, HeadingColor);
    }

    private Rect2 DetailBounds(Vector2 position)
    {
        float width = Mathf.Min(DetailWidthMeters, _bounds.Size.X);
        float height = Mathf.Min(width * DetailSize.Y / DetailSize.X, _bounds.Size.Y);
        var span = new Vector2(width, height);
        var focus = new Rect2(position, Vector2.Zero);
        foreach (var berth in _map.Berths)
        {
            var extent = focus.Expand(berth);
            var margins = Vector2.One * (2 * DetailBerthMarginMeters);
            if (extent.Size.X + margins.X <= width && extent.Size.Y + margins.Y <= height)
                focus = extent;
        }
        var start = (focus.GetCenter() - span * 0.5f).Clamp(_bounds.Position, _bounds.End - span);
        return new Rect2(start, span);
    }

    private BoatChartPlot AddPlot(string name, Vector2 position, Vector2 size, bool detailed)
    {
        var clip = new Control { Name = name, Position = position, Size = size, ClipContents = true };
        var plot = new BoatChartPlot();
        plot.Configure(_map, _bounds, size, detailed);
        AddChild(clip);
        clip.AddChild(plot);
        return plot;
    }

    private void DrawText(string text, float x, float y, int size, Color color) =>
        DrawString(GetThemeDefaultFont(), new Vector2(x, y), text, fontSize: size, modulate: color);
}
