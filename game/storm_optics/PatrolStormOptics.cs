using Godot;
using System;

public partial class PatrolStormOptics : CanvasLayer
{
    private WetGlass _water;
    private bool _preparingDryDraw;

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null) { Hide(); return; }
        _water = new WetGlass(GetNode<MultiMeshInstance2D>("Drops"), GetNode<MultiMeshInstance2D>("Runoff"),
            GetNode<MultiMeshInstance2D>("LightScatter"), GetNode<ColorRect>("ThinFilm"), GetNode<MultiMeshInstance2D>("ImpactBlur"),
            GetNode<BackBufferCopy>("WetGlassCopy"));
        // Canvas items queue their draw commands before FramePreDraw. Keep the cleared layer visible through that first draw.
        _preparingDryDraw = true;
        Reset();
        RenderingServer.FramePostDraw += FinishFirstDraw;
    }

    private void FinishFirstDraw()
    {
        var size = GetViewport().GetVisibleRect().Size;
        if (!WetGlass.CanDraw(size)) return;
        if (!Visible)
        {
            if (_water.HasWater) Visible = true;
            else Reset();
            return;
        }
        RenderingServer.FramePostDraw -= FinishFirstDraw;
        _preparingDryDraw = false;
        if (!_water.HasWater) Reset();
    }

    internal void Reset()
    {
        _water?.Clear();
        var size = GetViewport().GetVisibleRect().Size;
        bool prepare = _preparingDryDraw && WetGlass.CanDraw(size);
        if (prepare) _water.PrepareDryDraw(size);
        Visible = prepare;
    }

    public override void _ExitTree()
    {
        if (_preparingDryDraw) RenderingServer.FramePostDraw -= FinishFirstDraw;
        _preparingDryDraw = false;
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
        var size = GetViewport().GetVisibleRect().Size;
        _water.Advance(delta, rain, screenWind, size);
        Visible = WetGlass.CanDraw(size) && (_preparingDryDraw || _water.HasWater);
    }
}
