using Godot;
using System;

public partial class LighthousePreview : SubViewport
{
    private const int FramesPerRefresh = 8;
    private static readonly Vector2I MaxRenderSize = new(960, 540);
    private static readonly Vector2I InactiveSize = new(2, 2);

    private TextureRect _surface;
    private Window _window;
    private WatchStation _station;
    private ObservationPoint _point;
    private Camera3D _source, _lens;
    private bool _open;
    private int _framesRemaining;

    public override void _Ready()
    {
        _lens = GetNode<Camera3D>("Lens");
        _surface = GetNode<TextureRect>("%PreviewImage");
        _surface.Texture = GetTexture();
        _surface.Resized += ResizePreview;
        _window = GetWindow();
        _window.SizeChanged += ResizePreview;
        _window.OutputMaxLinearValueChanged += OutputChanged;
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        StopPreview();
        if (IsInstanceValid(_window))
        {
            _window.SizeChanged -= ResizePreview;
            _window.OutputMaxLinearValueChanged -= OutputChanged;
        }
        if (IsInstanceValid(_surface)) _surface.Resized -= ResizePreview;
    }

    internal void Bind(ObservationPoint point, Camera3D source, Compositor compositor, WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(compositor);
        _point = point;
        _source = source;
        _station = station ?? throw new ArgumentNullException(nameof(station));
        _lens.Compositor = compositor;
    }

    internal void ApplyMask(Shader shader) => _surface.Material = new ShaderMaterial { Shader = shader };

    internal void StartPreview()
    {
        if (!IsInstanceValid(_point) || !IsInstanceValid(_source))
            throw new InvalidOperationException("The settings preview needs an observation point and a source camera.");
        World3D = _source.GetWorld3D();
        _lens.Far = _source.Far;
        _point.Frame(_lens);
        SyncQuality();
        _open = true;
        ResizePreview();
        Refresh();
        SetProcess(!_station.SummitPreviewReady);
    }

    internal void RefreshQuality(bool sceneQualityChanged)
    {
        if (!_open) return;
        if (SyncQuality() || sceneQualityChanged) Refresh();
    }

    internal void StopPreview()
    {
        _open = false;
        SetProcess(false);
        if (IsInstanceValid(_station)) _station.EndSummitPreview();
        if (_framesRemaining > 0) FinishRefresh();
        if (Size != InactiveSize) Size = InactiveSize;
    }

    // The player simulation stays paused while the observation view requests its own landmark.
    public override void _Process(double delta)
    {
        _station.AdvanceSummitPreview(_lens.GlobalPosition);
        if (!_station.SummitPreviewReady) return;
        SetProcess(false);
        Refresh();
    }

    private bool SyncQuality()
    {
        var previous = (UseHdr2D, Scaling3DMode, Scaling3DScale, Msaa3D, ScreenSpaceAA);
        var current = (_window.UseHdr2D, _window.Scaling3DMode, _window.Scaling3DScale, _window.Msaa3D, _window.ScreenSpaceAA);
        if (previous == current) return false;
        if (UseHdr2D != current.UseHdr2D) UseHdr2D = current.UseHdr2D;
        if (Scaling3DMode != current.Scaling3DMode) Scaling3DMode = current.Scaling3DMode;
        if (Scaling3DScale != current.Scaling3DScale) Scaling3DScale = current.Scaling3DScale;
        if (Msaa3D != current.Msaa3D) Msaa3D = current.Msaa3D;
        if (ScreenSpaceAA != current.ScreenSpaceAA) ScreenSpaceAA = current.ScreenSpaceAA;
        return true;
    }

    private void ResizePreview()
    {
        if (!_open) return;
        var pixels = (_surface.Size * _surface.GetGlobalTransformWithCanvas().Scale
            * _window.GetFinalTransform().Scale).Max(InactiveSize);
        float scale = Mathf.Min(1f, Mathf.Min(MaxRenderSize.X / pixels.X, MaxRenderSize.Y / pixels.Y));
        var size = ((Vector2I)(pixels * scale).Round()).Max(InactiveSize);
        if (Size == size) return;
        Size = size;
        Refresh();
    }

    private void OutputChanged(double _)
    {
        if (!_open) return;
        SyncQuality();
        Refresh();
    }

    private void Refresh()
    {
        if (_framesRemaining == 0)
        {
            RenderingServer.FramePostDraw += CountDraw;
            RenderTargetUpdateMode = UpdateMode.Always;
        }
        _framesRemaining = FramesPerRefresh;
    }

    private void CountDraw()
    {
        if (_framesRemaining == 1) FinishRefresh();
        else _framesRemaining--;
    }

    private void FinishRefresh()
    {
        RenderingServer.FramePostDraw -= CountDraw;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        _framesRemaining = 0;
    }
}
