using Godot;
using System;

public partial class PatrolStormOptics : CanvasLayer
{
    private WetGlass _water;

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null) { Hide(); return; }
        _water = new WetGlass(GetNode<MultiMeshInstance2D>("Drops"), GetNode<MultiMeshInstance2D>("Runoff"),
            GetNode<MultiMeshInstance2D>("LightScatter"), GetNode<ColorRect>("ThinFilm"), GetNode<MultiMeshInstance2D>("ImpactBlur"));
        Reset();
    }

    internal void Reset()
    {
        _water?.Clear();
        Hide();
    }

    public override void _ExitTree()
    {
        _water?.Dispose();
        _water = null;
        RequestReady();
    }

    internal void Advance(float delta, float rain, Vector2 screenWind)
    {
        if (!float.IsFinite(delta) || delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta));
        if (!screenWind.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(screenWind));
        if (!float.IsFinite(rain) || rain < 0 || rain > 1)
            throw new ArgumentOutOfRangeException(nameof(rain));
        if (_water == null) return;
        _water.Advance(delta, rain, screenWind, GetViewport().GetVisibleRect().Size);
        Visible = _water.HasWater;
    }
}
