using Godot;
using System.Collections.Generic;

public partial class WaterlineView : CanvasLayer
{
    private const int CapturePixelBudget = 1280 * 720;
    private const float CaptureScale = 0.75f;
    private const int MaxShadowAtlasSize = 1024;
    private const float NativeEntryMeters = 0.85f;
    private const float NativeExitMeters = 0.60f;
    private const float SecondsBeforeNative = 0.10f;
    private const float FogRefreshDistanceMeters = 1.0f;
    private const float FogRefreshAngleRadians = 0.10f;
    private const ulong FogRefreshMilliseconds = 250;
    private SubViewport _capture, _fullCapture, _activeCapture;
    private Camera3D _camera, _fullCamera;
    private FogHistoryCamera _fogHistory;
    private ShaderMaterial _composite;
    private Ocean _sea;
    private MaritimeLight _air;
    private UnderwaterOpticsEffect _optics;
    private WaterMotes _motes;
    private Compositor _inheritedCompositor, _waterCompositor;
    private readonly List<OilPaintEffect> _waterPaints = new();
    private Rid _waterEnvironment;
    private Viewport _suspendedAirView;
    private float _coveredSeconds;
    private bool _clipsSea;
    private Transform3D _lastAirPose;
    private Projection _lastProjection;
    private Vector2I _lastResolution;
    private ulong _lastAirTime;
    private bool _prepared;

    internal readonly record struct Contact(Vector4 Depths, float EyeDepth, bool CoversView);
    internal bool UsesSpectralFog => _optics != null;
    internal bool RendersFullResolution => _activeCapture != null && _activeCapture == _fullCapture;

    internal void Bind(Ocean sea, MaritimeLight air, Node station)
    {
        _sea = sea;
        _air = air;
        _prepared = false;
        _capture = GetNode<SubViewport>("Capture");
        _camera = _capture.GetNode<Camera3D>("Camera");
        _fullCapture = GetNode<SubViewport>("FullCapture");
        _fullCamera = _fullCapture.GetNode<Camera3D>("Camera");
        _fogHistory = _capture.GetNode<FogHistoryCamera>("FogHistory");
        _fogHistory.Bind(station);
        _composite = (ShaderMaterial)GetNode<ColorRect>("Split").Material;
        if (!UnderwaterOpticsEffect.Supported) return;
        _optics = new UnderwaterOpticsEffect();
        _motes ??= new WaterMotes(this);
    }

    internal bool NeedsPreparation(Camera3D eye) => !_prepared || _capture.Size != TargetSize(eye.GetViewport());

    internal void Prepare(Camera3D eye, Godot.Environment water, CoastalWaterOptics.Medium medium, float eyeDepth)
    {
        ConfigureCapture(_capture, eye.GetViewport());
        ConfigureWaterCamera(_capture, _camera, eye, water, medium, eyeDepth);
        _fogHistory.PrepareLighting(eye);
        _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void Draw(Camera3D eye, Contact contact, float seconds, Godot.Environment water, CoastalWaterOptics.Medium medium)
    {
        bool full = UseFullCapture(contact, seconds);
        var capture = full ? _fullCapture : _capture;
        var camera = full ? _fullCamera : _camera;
        ConfigureCapture(capture, eye.GetViewport());
        ConfigureWaterCamera(capture, camera, eye, water, medium, contact.EyeDepth);
        _motes?.SetVisible(true);
        if (contact.CoversView) DrawCoveredAir(eye, contact.EyeDepth);
        else DrawVisibleAir(eye, contact.Depths);
        _composite.SetShaderParameter("corner_depth_m", contact.Depths);
        ActivateCapture(capture);
    }

    private bool UseFullCapture(Contact contact, float seconds)
    {
        if (contact.CoversView && RendersFullResolution && contact.EyeDepth >= NativeExitMeters) return true;
        _coveredSeconds = contact.CoversView && contact.EyeDepth >= NativeEntryMeters ? _coveredSeconds + seconds : 0f;
        return _coveredSeconds >= SecondsBeforeNative;
    }

    private void ActivateCapture(SubViewport capture)
    {
        if (_activeCapture != capture)
        {
            ParkCapture();
            _activeCapture = capture;
            _composite.SetShaderParameter("water_view", capture.GetTexture());
            capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        }
        if (!Visible) Show();
    }

    private void DrawCoveredAir(Camera3D eye, float eyeDepth)
    {
        ClearSeaClip();
        if (eyeDepth < NativeExitMeters || AirNeedsRefresh(eye))
        {
            RefreshAirView(eye);
            _fogHistory.Draw(eye);
        }
        else SuspendAirView(eye.GetViewport());
    }

    private void DrawVisibleAir(Camera3D eye, Vector4 depths)
    {
        _fogHistory.Restore();
        RefreshAirView(eye);
        var origin = eye.GetCameraTransform().Origin;
        _sea.SetInstanceShaderParameter("split_eye", new Vector4(origin.X, origin.Y, origin.Z, 1));
        _sea.SetInstanceShaderParameter("split_depths", depths);
        _clipsSea = true;
    }

    public void EndCapture()
    {
        _fogHistory.Restore();
        ResumeAirView();
        _lastAirTime = 0;
        _coveredSeconds = 0;
        ClearSeaClip();
        ParkCapture();
        _motes?.SetVisible(false);
        if (Visible) Hide();
    }

    private void ParkCapture()
    {
        if (_activeCapture == null) return;
        _activeCapture.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _activeCapture = null;
    }

    public override void _ExitTree()
    {
        ClearWaterPaints();
        _optics?.ReleaseOnRenderThread();
        _optics = null;
        _inheritedCompositor = _waterCompositor = null;
    }

    private bool AirNeedsRefresh(Camera3D eye)
    {
        var pose = eye.GetCameraTransform();
        return _lastAirTime == 0 || Time.GetTicksMsec() - _lastAirTime >= FogRefreshMilliseconds
            || pose.Origin.DistanceSquaredTo(_lastAirPose.Origin) >= FogRefreshDistanceMeters * FogRefreshDistanceMeters
            || pose.Basis.GetRotationQuaternion().AngleTo(_lastAirPose.Basis.GetRotationQuaternion()) >= FogRefreshAngleRadians
            || (Vector2I)eye.GetViewport().GetTexture().GetSize() != _lastResolution || eye.GetCameraProjection() != _lastProjection;
    }

    // Let the covered air pass update at the new pose before parking its fog buffers again.
    private void RefreshAirView(Camera3D eye)
    {
        ResumeAirView();
        _lastAirPose = eye.GetCameraTransform();
        _lastProjection = eye.GetCameraProjection();
        _lastResolution = (Vector2I)eye.GetViewport().GetTexture().GetSize();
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

    private void ConfigureCapture(SubViewport capture, Viewport source)
    {
        bool full = capture == _fullCapture;
        var size = full ? ((Vector2I)(source.GetTexture().GetSize() * source.Scaling3DScale).Floor()).Max(Vector2I.One * 2)
            : TargetSize(source);
        if (capture.Size != size) capture.Size = size;
        if (full && capture.Msaa3D != source.Msaa3D) capture.Msaa3D = source.Msaa3D;
        int shadows = Mathf.Min(source.PositionalShadowAtlasSize, MaxShadowAtlasSize);
        if (capture.PositionalShadowAtlasSize != shadows) capture.PositionalShadowAtlasSize = shadows;
        if (!full) _prepared = true;
    }

    private void ConfigureWaterCamera(SubViewport capture, Camera3D camera, Camera3D eye, Godot.Environment water,
        CoastalWaterOptics.Medium medium, float eyeDepth)
    {
        if (capture.World3D != eye.GetWorld3D()) capture.World3D = eye.GetWorld3D();
        if (capture.GetCamera3D() != camera) camera.MakeCurrent();
        uint mask = eye.CullMask & ~(uint)CoastalSubmersion.AirborneMask;
        if (_motes != null) mask |= WaterMotes.Layer;
        if (camera.CullMask != mask) camera.CullMask = mask;
        if (camera.Environment != water) camera.Environment = water;
        float far = Mathf.Clamp(Mathf.Ceil(medium.FarDistance), eye.Near + 0.01f, eye.Far);
        AlignProjection(camera, eye, far);
        if (camera.Attributes != eye.Attributes) camera.Attributes = eye.Attributes;
        var compositor = WaterCompositor(eye.Compositor ?? _air.Compositor, water.GetRid());
        if (camera.Compositor != compositor) camera.Compositor = compositor;
        if (_optics == null) return;
        var (direction, energy) = CoastalWaterOptics.RefractedSun(_air.Sun);
        float waveSeconds = _sea.VoyageWaveSeconds;
        _optics.Publish(new(water.GetRid(), medium, eyeDepth, direction, energy, waveSeconds));
        _motes.Observe(camera.GlobalPosition, eyeDepth, waveSeconds, energy);
    }

    private Compositor WaterCompositor(Compositor inherited, Rid environment)
    {
        if (_optics == null) return inherited;
        if (_waterCompositor != null && inherited == _inheritedCompositor && _waterEnvironment == environment) return _waterCompositor;
        ClearWaterPaints();
        _waterEnvironment = environment;
        _inheritedCompositor = inherited;
        Godot.Collections.Array<CompositorEffect> effects = [_optics];
        if (inherited != null)
            foreach (var effect in inherited.CompositorEffects)
            {
                if (effect is CloudRenderEffect or ShoreSprayResolveEffect) continue;
                if (effect is OilPaintEffect paint)
                {
                    _waterPaints.Add(paint);
                    paint.SetWaterEnvironment(environment, true);
                }
                effects.Add(effect);
            }
        return _waterCompositor = new Compositor { CompositorEffects = effects };
    }

    private void ClearWaterPaints()
    {
        foreach (var paint in _waterPaints) paint.SetWaterEnvironment(_waterEnvironment, false);
        _waterPaints.Clear();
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
