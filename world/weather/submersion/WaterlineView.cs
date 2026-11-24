using Godot;

public partial class WaterlineView : CanvasLayer
{
    private const int CapturePixelBudget = 1280 * 720;
    private const float CaptureScale = 0.75f;
    private const int MaxShadowAtlasSize = 1024;
    private const float ThreeDecadesOfExtinction = 3f * CoastalWaterOptics.DecimalExtinction;
    private const float FogRefreshDistanceMeters = 1.0f;
    private const float FogRefreshAngleRadians = 0.10f;
    private const ulong FogRefreshMilliseconds = 250;
    private SubViewport _capture;
    private Camera3D _camera;
    private FogHistoryCamera _fogHistory;
    private ShaderMaterial _composite;
    private Ocean _sea;
    private Viewport _suspendedAirView;
    private bool _clipsSea;
    private Transform3D _lastAirPose;
    private Projection _lastProjection;
    private Vector2I _lastResolution;
    private ulong _lastAirTime;
    private bool _prepared;

    public void Bind(Ocean sea, Node station)
    {
        _sea = sea;
        _capture = GetNode<SubViewport>("Capture");
        _camera = _capture.GetNode<Camera3D>("Camera");
        _fogHistory = _capture.GetNode<FogHistoryCamera>("FogHistory");
        _fogHistory.Bind(station);
        _composite = (ShaderMaterial)GetNode<ColorRect>("Split").Material;
        _composite.SetShaderParameter("water_view", _capture.GetTexture());
    }

    internal bool NeedsPreparation(Camera3D eye) => !_prepared || _capture.Size != TargetSize(eye.GetViewport());

    internal void Prepare(Camera3D eye, Godot.Environment water)
    {
        ConfigureCapture(eye, water);
        _fogHistory.PrepareLighting(eye);
        _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    public void Draw(Camera3D eye, Vector4 depths, bool coversView, Godot.Environment water)
    {
        ConfigureCapture(eye, water);
        _composite.SetShaderParameter("corner_depth_m", depths);
        if (coversView)
        {
            ClearSeaClip();
            if (AirNeedsRefresh(eye))
            {
                RefreshAirView(eye);
                _fogHistory.Draw(eye);
            }
            else SuspendAirView(eye.GetViewport());
        }
        else
        {
            _fogHistory.Restore();
            RefreshAirView(eye);
            var origin = eye.GetCameraTransform().Origin;
            _sea.SetInstanceShaderParameter("split_eye", new Vector4(origin.X, origin.Y, origin.Z, 1));
            _sea.SetInstanceShaderParameter("split_depths", depths);
            _clipsSea = true;
        }
        if (!Visible)
        {
            _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            Show();
        }
    }

    public void EndCapture()
    {
        _fogHistory.Restore();
        ResumeAirView();
        _lastAirTime = 0;
        if (!Visible) return;
        Hide();
        _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        ClearSeaClip();
    }

    private bool AirNeedsRefresh(Camera3D eye)
    {
        var pose = eye.GetCameraTransform();
        return _lastAirTime == 0 || Time.GetTicksMsec() - _lastAirTime >= FogRefreshMilliseconds
            || pose.Origin.DistanceSquaredTo(_lastAirPose.Origin) >= FogRefreshDistanceMeters * FogRefreshDistanceMeters
            || pose.Basis.GetRotationQuaternion().AngleTo(_lastAirPose.Basis.GetRotationQuaternion()) >= FogRefreshAngleRadians
            || _capture.Size != _lastResolution || eye.GetCameraProjection() != _lastProjection;
    }

    // Let the covered air pass update at the new pose before parking its fog buffers again.
    private void RefreshAirView(Camera3D eye)
    {
        ResumeAirView();
        _lastAirPose = eye.GetCameraTransform();
        _lastProjection = eye.GetCameraProjection();
        _lastResolution = _capture.Size;
        _lastAirTime = Time.GetTicksMsec();
    }

    private void ClearSeaClip()
    {
        if (!_clipsSea) return;
        _sea.SetInstanceShaderParameter("split_eye", Vector4.Zero);
        _clipsSea = false;
    }

    // Suspending the air pass keeps its volumetric fog buffers intact until the sky is visible again.
    private void SuspendAirView(Viewport viewport)
    {
        if (viewport.Disable3D) return;
        _suspendedAirView = viewport;
        viewport.Disable3D = true;
    }

    private void ResumeAirView()
    {
        if (_suspendedAirView == null) return;
        _suspendedAirView.Disable3D = false;
        _suspendedAirView = null;
    }

    private static Vector2I TargetSize(Viewport source)
    {
        var size = source.GetTexture().GetSize();
        float pixelScale = Mathf.Sqrt(CapturePixelBudget / (size.X * size.Y));
        float scale = Mathf.Min(pixelScale, CaptureScale * Mathf.Min(1f, source.Scaling3DScale));
        return ((Vector2I)(size * scale).Floor()).Max(Vector2I.One * 2);
    }

    private void ConfigureCapture(Camera3D eye, Godot.Environment water)
    {
        var source = eye.GetViewport();
        if (_capture.World3D != eye.GetWorld3D()) _capture.World3D = eye.GetWorld3D();
        if (_capture.GetCamera3D() != _camera) _camera.MakeCurrent();
        var size = TargetSize(source);
        if (_capture.Size != size) _capture.Size = size;
        int shadows = Mathf.Min(source.PositionalShadowAtlasSize, MaxShadowAtlasSize);
        if (_capture.PositionalShadowAtlasSize != shadows) _capture.PositionalShadowAtlasSize = shadows;
        uint mask = eye.CullMask & ~(uint)CoastalSubmersion.AirborneMask;
        if (_camera.CullMask != mask) _camera.CullMask = mask;
        if (_camera.Environment != water) _camera.Environment = water;
        float far = Mathf.Clamp(Mathf.Ceil(ThreeDecadesOfExtinction / water.FogDensity), eye.Near + 0.01f, eye.Far);
        AlignProjection(_camera, eye, far);
        if (_camera.Attributes != eye.Attributes) _camera.Attributes = eye.Attributes;
        if (_camera.Compositor != eye.Compositor) _camera.Compositor = eye.Compositor;
        _prepared = true;
    }

    internal static void AlignProjection(Camera3D target, Camera3D eye, float far)
    {
        target.GlobalTransform = eye.GetCameraTransform();
        if (target.Far != far) target.Far = far;
        if (target.KeepAspect != eye.KeepAspect) target.KeepAspect = eye.KeepAspect;
        if (target.Projection != eye.Projection) target.Projection = eye.Projection;
        if (target.Fov != eye.Fov) target.Fov = eye.Fov;
        if (target.Size != eye.Size) target.Size = eye.Size;
        if (target.FrustumOffset != eye.FrustumOffset) target.FrustumOffset = eye.FrustumOffset;
        if (target.Near != eye.Near) target.Near = eye.Near;
    }
}
