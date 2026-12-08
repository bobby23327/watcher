using Godot;
using System;
using System.Collections.Generic;

public partial class ControlsSettingsPage
{
    internal bool IsCapturingBinding => _captureSlot.HasValue;
}

internal sealed class SettingsPageRenderCache : IDisposable
{
    private const int StableFramesBeforeCapture = 3;
    private const ulong InterpolationSettleTicks = 2;
    private const int MaxCachePixels = 4 * 1024 * 1024;
    private readonly Control _source;
    private readonly Viewport _host;
    private readonly Window _window;
    private readonly ScrollBar _horizontal, _vertical;
    private readonly List<CanvasItem> _layout = [];
    private readonly List<CanvasItem> _pageItems = [];
    private Control _page;
    private CanvasItem _liveParent, _pageList;
    private CanvasItemMaterial _blend;
    private Rid _viewport, _canvas, _sourceParent, _image;
    private Vector2I _rasterSize;
    private int _settleFrames;
    private ulong _earliestCaptureTick;
    private bool _observingFrame, _cached, _topologyChanged, _draggingSlider;

    internal SettingsPageRenderCache(ScrollContainer scroll, Control source)
    {
        _source = source;
        _host = scroll.GetViewport();
        _window = scroll.GetWindow();
        _horizontal = scroll.GetHScrollBar();
        _vertical = scroll.GetVScrollBar();
        _host.SizeChanged += Invalidate;
        _window.OutputMaxLinearValueChanged += OutputChanged;
        _horizontal.ValueChanged += ScrollChanged;
        _vertical.ValueChanged += ScrollChanged;
    }

    internal void SetPage(Control page)
    {
        if (ReferenceEquals(_page, page)) return;
        RestoreLiveDrawing();
        StopWaiting();
        DisconnectPage();
        _page = page;
        if (_page == null)
        {
            ReleaseTarget();
            return;
        }

        _liveParent = (CanvasItem)_source.GetParent();
        _pageList = (CanvasItem)page.GetParent();
        _blend ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };
        for (var item = _liveParent; item != null; item = item.GetParent() as CanvasItem)
        {
            item.ItemRectChanged += Invalidate;
            _layout.Add(item);
        }
        _topologyChanged = true;
        Invalidate();
    }

    internal void Invalidate()
    {
        if (_page == null) return;
        RestoreLiveDrawing();
        _settleFrames = StableFramesBeforeCapture;
        _earliestCaptureTick = Engine.GetPhysicsFrames() + InterpolationSettleTicks;
        if (_observingFrame) return;
        RenderingServer.FramePreDraw += CaptureWhenSettled;
        _observingFrame = true;
    }

    private void CaptureWhenSettled()
    {
        if (!_page.IsVisibleInTree() || _source.Modulate != Colors.White) return;
        if (Engine.GetPhysicsFrames() < _earliestCaptureTick || --_settleFrames > 0) return;
        if (_topologyChanged)
        {
            DisconnectPageItems();
            ObservePageItem(_source);
            _topologyChanged = false;
            Invalidate();
            return;
        }
        StopWaiting();
        if (_draggingSlider || _page is ControlsSettingsPage { IsCapturingBinding: true }) return;
        if (!TryGetRaster(out var raster, out var parentToPixels))
        {
            ReleaseTarget();
            return;
        }
        Capture(raster, parentToPixels);
    }

    private bool TryGetRaster(out Rect2 raster, out Transform2D parentToPixels)
    {
        raster = default;
        parentToPixels = default;
        if (!_host.UseHdr2D || _host.Msaa2D != Viewport.Msaa.Disabled || _host.Snap2DTransformsToPixel)
            return false;

        parentToPixels = ToRaster(_liveParent);
        if (parentToPixels.X.Y != 0f || parentToPixels.Y.X != 0f ||
            parentToPixels.X.X <= 0f || parentToPixels.Y.Y <= 0f) return false;

        var target = new Rect2(Vector2.Zero, _host.GetTexture().GetSize());
        var island = ToRaster(_source) * new Rect2(Vector2.Zero, _source.Size);
        Vector2 origin = island.Position.Floor();
        // The integral crop preserves the host's pixel grid and leaves the native scroll scissor intact.
        raster = new Rect2(origin, island.End.Ceil() - origin).Intersection(target);
        return raster.Size.X >= 2 && raster.Size.Y >= 2 && raster.Size.X * raster.Size.Y <= MaxCachePixels;
    }

    private Transform2D ToRaster(CanvasItem item)
    {
        var parent = item.GetParent() as CanvasItem;
        var inherited = parent != null ? ToRaster(parent) : item.GetViewportTransform();
        return inherited * item.GetTransform();
    }

    private void Capture(Rect2 raster, Transform2D parentToPixels)
    {
        if (!_viewport.IsValid) CreateTarget();
        var size = (Vector2I)raster.Size;
        if (_rasterSize != size)
        {
            RenderingServer.ViewportSetSize(_viewport, size.X, size.Y);
            _rasterSize = size;
        }

        var sourceToTarget = parentToPixels;
        sourceToTarget.Origin -= raster.Position;
        RenderingServer.CanvasItemSetTransform(_sourceParent, sourceToTarget);
        RenderingServer.CanvasItemSetParent(_image, _liveParent.GetCanvasItem());
        RenderingServer.CanvasItemSetDrawIndex(_image, _source.GetIndex());
        RenderingServer.CanvasItemSetVisibilityLayer(_image, _source.VisibilityLayer);
        RenderingServer.CanvasItemClear(_image);
        RenderingServer.CanvasItemAddTextureRect(_image, parentToPixels.AffineInverse() * raster,
            RenderingServer.ViewportGetTexture(_viewport));

        // Only the renderer changes parents, so text oversampling and GUI state stay in the host viewport.
        RenderingServer.CanvasItemSetParent(_source.GetCanvasItem(), _sourceParent);
        RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Once);
        RenderingServer.CanvasItemSetVisible(_image, true);
        _cached = true;
    }

    private void CreateTarget()
    {
        _viewport = RenderingServer.ViewportCreate();
        _canvas = RenderingServer.CanvasCreate();
        _sourceParent = RenderingServer.CanvasItemCreate();
        _image = RenderingServer.CanvasItemCreate();

        // A transparent HDR canvas stores associated alpha, matching source-over in the host.
        RenderingServer.CanvasItemSetMaterial(_image, _blend.GetRid());
        RenderingServer.CanvasItemSetDefaultTextureFilter(_image, RenderingServer.CanvasItemTextureFilter.Nearest);
        // The capture offset maps the final layout directly onto native pixels.
        RenderingServer.CanvasItemSetInterpolated(_sourceParent, false);
        RenderingServer.CanvasItemSetInterpolated(_image, false);
        RenderingServer.CanvasItemSetParent(_sourceParent, _canvas);
        RenderingServer.ViewportAttachCanvas(_viewport, _canvas);
        RenderingServer.ViewportSetParentViewport(_viewport, _host.GetViewportRid());
        RenderingServer.ViewportSetDisable3D(_viewport, true);
        RenderingServer.ViewportSetUseHdr2D(_viewport, true);
        RenderingServer.ViewportSetTransparentBackground(_viewport, true);
        RenderingServer.ViewportSetSnap2DVerticesToPixel(_viewport, _host.Snap2DVerticesToPixel);
        RenderingServer.ViewportSetCanvasCullMask(_viewport, _host.CanvasCullMask);
        RenderingServer.ViewportSetActive(_viewport, true);
    }

    private void RestoreLiveDrawing()
    {
        if (!_cached) return;
        _cached = false;
        RenderingServer.CanvasItemSetVisible(_image, false);
        RenderingServer.ViewportSetUpdateMode(_viewport, RenderingServer.ViewportUpdateMode.Disabled);
        if (GodotObject.IsInstanceValid(_source) && _source.IsInsideTree())
            RenderingServer.CanvasItemSetParent(_source.GetCanvasItem(), _liveParent.GetCanvasItem());
    }

    private void ObservePageItem(CanvasItem item)
    {
        item.Draw += Invalidate;
        item.ItemRectChanged += Invalidate;
        item.VisibilityChanged += Invalidate;
        item.ChildOrderChanged += PageTreeChanged;
        if (item is Slider slider)
        {
            slider.DragStarted += SliderDragStarted;
            slider.DragEnded += SliderDragEnded;
        }
        _pageItems.Add(item);
        if (ReferenceEquals(item, _pageList))
        {
            ObservePageItem(_page);
            return;
        }

        for (int index = 0; index < item.GetChildCount(); index++)
            if (item.GetChild(index) is CanvasItem child) ObservePageItem(child);
    }

    private void PageTreeChanged()
    {
        _topologyChanged = true;
        Invalidate();
    }

    private void SliderDragStarted()
    {
        _draggingSlider = true;
        Invalidate();
    }

    private void SliderDragEnded(bool _)
    {
        _draggingSlider = false;
        Invalidate();
    }

    private void DisconnectPageItems()
    {
        foreach (var item in _pageItems)
        {
            if (!GodotObject.IsInstanceValid(item)) continue;
            item.Draw -= Invalidate;
            item.ItemRectChanged -= Invalidate;
            item.VisibilityChanged -= Invalidate;
            item.ChildOrderChanged -= PageTreeChanged;
            if (item is Slider slider)
            {
                slider.DragStarted -= SliderDragStarted;
                slider.DragEnded -= SliderDragEnded;
            }
        }
        _pageItems.Clear();
    }

    private void DisconnectPage()
    {
        DisconnectPageItems();
        foreach (var item in _layout)
            if (GodotObject.IsInstanceValid(item)) item.ItemRectChanged -= Invalidate;
        _layout.Clear();
        _liveParent = null;
        _pageList = null;
        _draggingSlider = false;
    }

    private void StopWaiting()
    {
        if (!_observingFrame) return;
        RenderingServer.FramePreDraw -= CaptureWhenSettled;
        _observingFrame = false;
    }

    private void ReleaseTarget()
    {
        if (!_viewport.IsValid) return;
        RenderingServer.FreeRid(_image);
        RenderingServer.FreeRid(_sourceParent);
        RenderingServer.FreeRid(_viewport);
        RenderingServer.FreeRid(_canvas);
        _image = _sourceParent = _viewport = _canvas = default;
        _rasterSize = default;
    }

    private void ScrollChanged(double _) => Invalidate();
    private void OutputChanged(double _) => Invalidate();

    public void Dispose()
    {
        SetPage(null);
        if (GodotObject.IsInstanceValid(_host)) _host.SizeChanged -= Invalidate;
        if (GodotObject.IsInstanceValid(_window)) _window.OutputMaxLinearValueChanged -= OutputChanged;
        if (GodotObject.IsInstanceValid(_horizontal)) _horizontal.ValueChanged -= ScrollChanged;
        if (GodotObject.IsInstanceValid(_vertical)) _vertical.ValueChanged -= ScrollChanged;
        _blend?.Dispose();
        _blend = null;
    }
}
