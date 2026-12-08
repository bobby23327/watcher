using Godot;
using System;

public partial class LighthousePreview : SubViewport
{
    private const int FramesPerRefresh = 8;
    private static readonly Vector2I MaxRenderSize = new(960, 540);
    private static readonly Vector2I InactiveSize = new(2, 2);
    private static readonly StringName ProgressUniform = "u_progress";
    private static readonly StringName TimeUniform = "u_time";
    private static readonly StringName ReduceMotionUniform = "u_reduce_motion";
    private static readonly StringName WindOffsetUniform = "u_wind_offset";

    private InkUniform<float> _publishedProgress, _publishedTime, _publishedReduceMotion;
    private InkUniform<Vector2> _publishedWindOffset;
    private TextureRect _surface;
    private ShaderMaterial _apertureMaterial;
    private Window _window;
    private WatchStation _station;
    private ObservationPoint _point;
    private Camera3D _source, _lens;
    private Vector2 _windDir, _windOffset;
    private float _gale, _apertureTime, _apertureProgress = 1f;
    private bool _open, _motion = true, _drawing;
    private bool _resizePending, _refreshPending;
    private int _framesRemaining;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _lens = GetNode<Camera3D>("Lens");
        _surface = GetNode<TextureRect>("%PreviewImage");
        _surface.Texture = GetTexture();
        _surface.Resized += RequestResize;
        _window = GetWindow();
        _window.OutputMaxLinearValueChanged += OutputChanged;
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        StopPreview();
        if (IsInstanceValid(_window))
        {
            _window.OutputMaxLinearValueChanged -= OutputChanged;
        }
        if (IsInstanceValid(_surface)) _surface.Resized -= RequestResize;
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

    internal void ApplyMask(Shader shader)
    {
        _apertureMaterial = new ShaderMaterial { Shader = shader };
        _publishedProgress = _publishedTime = _publishedReduceMotion = default;
        _publishedWindOffset = default;
        _publishedProgress.Publish(_apertureMaterial, ProgressUniform, _apertureProgress);
        _publishedReduceMotion.Publish(_apertureMaterial, ReduceMotionUniform, _motion ? 0f : 1f);
        _surface.Material = _apertureMaterial;
        UpdateProcessing();
    }

    internal void SetMotion(bool enabled)
    {
        if (_motion == enabled) return;
        _motion = enabled;
        if (_apertureMaterial != null)
            _publishedReduceMotion.Publish(_apertureMaterial, ReduceMotionUniform, enabled ? 0f : 1f);
        UpdateProcessing();
    }

    internal void SetWind(Vector2 direction, float gale)
    {
        _windDir = direction;
        _gale = gale;
    }

    internal void SetApertureProgress(float progress)
    {
        _apertureProgress = Mathf.Clamp(progress, 0f, 1f);
        if (_apertureMaterial != null)
            _publishedProgress.Publish(_apertureMaterial, ProgressUniform, _apertureProgress);
    }

    internal void StartPreview()
    {
        if (!IsInstanceValid(_point) || !IsInstanceValid(_source))
            throw new InvalidOperationException("The settings preview needs an observation point and a source camera.");
        World3D = _source.GetWorld3D();
        _lens.Far = _source.Far;
        _point.Frame(_lens);
        SyncQuality();
        _open = true;
        RequestResize();
        RequestRefresh();
        UpdateProcessing();
    }

    internal void RefreshQuality(bool sceneQualityChanged)
    {
        if (!_open) return;
        if (SyncQuality() || sceneQualityChanged) RequestRefresh();
    }

    internal void StopPreview()
    {
        _open = false;
        SetProcess(false);
        ClearPendingUpdate();
        if (IsInstanceValid(_station)) _station.EndSummitPreview();
        FinishRefresh();
        if (Size != InactiveSize) Size = InactiveSize;
    }

    private void UpdateProcessing()
    {
        bool needsSummit = _open && IsInstanceValid(_station) && !_station.SummitPreviewReady;
        bool needsEdgeFlow = _open && _motion && _apertureMaterial != null;
        SetProcess(needsSummit || needsEdgeFlow);
    }

    // The player simulation stays paused while the observation view requests its own landmark
    // and the torn-ink aperture border continues flowing smoothly on the 2D canvas.
    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (IsInstanceValid(_station) && !_station.SummitPreviewReady)
        {
            _station.AdvanceSummitPreview(_lens.GlobalPosition);
            if (_station.SummitPreviewReady)
            {
                RequestRefresh();
                UpdateProcessing();
            }
        }
        if (_motion && _apertureMaterial != null)
        {
            _apertureTime += dt;
            _windOffset += _windDir * (dt * (0.2f + _gale) * 0.04f);
            _publishedTime.Publish(_apertureMaterial, TimeUniform, _apertureTime);
            _publishedWindOffset.Publish(_apertureMaterial, WindOffsetUniform, _windOffset);
        }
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

    private bool ResizePreview()
    {
        var pixels = (_surface.Size * _surface.GetGlobalTransformWithCanvas().Scale
            * _window.GetFinalTransform().Scale).Max(InactiveSize);
        float scale = Mathf.Min(1f, Mathf.Min(MaxRenderSize.X / pixels.X, MaxRenderSize.Y / pixels.Y));
        var size = ((Vector2I)(pixels * scale).Round()).Max(InactiveSize);
        if (Size == size) return false;
        Size = size;
        return true;
    }

    private void OutputChanged(double _)
    {
        if (!_open) return;
        SyncQuality();
        RequestRefresh();
    }

    internal void RequestResize()
    {
        if (!_open) return;
        ScheduleUpdate();
        _resizePending = true;
    }

    private void RequestRefresh()
    {
        ScheduleUpdate();
        _refreshPending = true;
        EnableDrawing();
    }

    private void ScheduleUpdate()
    {
        if (!_resizePending && !_refreshPending) RenderingServer.FramePreDraw += ApplyPendingUpdate;
    }

    private void ApplyPendingUpdate()
    {
        bool resize = _resizePending, refresh = _refreshPending;
        ClearPendingUpdate();
        if (resize) refresh |= ResizePreview();
        if (!refresh) return;
        EnableDrawing();
        _framesRemaining = FramesPerRefresh;
    }

    private void ClearPendingUpdate()
    {
        if (_resizePending || _refreshPending) RenderingServer.FramePreDraw -= ApplyPendingUpdate;
        _resizePending = _refreshPending = false;
    }

    private void CountDraw()
    {
        if (_framesRemaining > 0) _framesRemaining--;
        if (_framesRemaining == 0 && !_refreshPending) FinishRefresh();
    }

    private void EnableDrawing()
    {
        if (_drawing) return;
        RenderingServer.FramePostDraw += CountDraw;
        _drawing = true;
        RenderTargetUpdateMode = UpdateMode.Always;
    }

    private void FinishRefresh()
    {
        if (!_drawing) return;
        RenderingServer.FramePostDraw -= CountDraw;
        _drawing = false;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        _framesRemaining = 0;
    }
}
