using Godot;
using System;
using System.Collections.Generic;

public partial class WaterlineView : CanvasLayer
{
    private const int CapturePixelBudget = 1280 * 720;
    private const float CaptureScale = 0.75f;
    private const int MaxShadowAtlasSize = 1024;
    private const int MaxCaptureShadowLightChecks = 64;
    private const float CaptureShadowFrustumMarginMeters = 0.25f;
    private const float NativeEntryMeters = 0.85f;
    private const float NativeExitMeters = 0.60f;
    private const float SecondsBeforeNative = 0.10f;
    private const float PrepareAboveWaterMeters = 1.25f;
    private const float PrepareLeadSeconds = 0.25f;
    private const float CaptureStandbySeconds = 1f;
    private const float FogRefreshDistanceMeters = 1.0f;
    private const float FogRefreshAngleRadians = 0.10f;
    private const ulong FogRefreshMilliseconds = 250;
    private static readonly Vector2I StandbySize = Vector2I.One * 2;
    private SubViewport _capture;
    private Camera3D _camera;
    private Viewport _nativeTarget;
    private FogHistoryCamera _fogHistory;
    private ShaderMaterial _composite;
    private Ocean _sea;
    private MaritimeLight _air;
    private UnderwaterOpticsEffect _optics;
    private WaterMotes _motes;
    private Compositor _inheritedCompositor, _waterCompositor;
    private readonly List<OilPaintEffect> _waterPaints = new();
    private readonly HashSet<Light3D> _captureLights = new();
    private Rid _waterEnvironment;
    private readonly Viewport3DSuspension _airDrawSuspension = new();
    private float _coveredSeconds;
    private float _splitIdleSeconds;
    private DryEye? _previousDryEye;
    private Transform3D _lastAirPose;
    private Projection _lastProjection;
    private Vector2I _lastResolution;
    private ulong _lastAirTime;

    internal readonly record struct Contact(Vector4 Depths, float EyeDepth, bool CoversView);
    private readonly record struct DryEye(float Height, float Immersion);
    internal bool UsesSpectralFog => _optics != null;
    internal bool RendersFullResolution => _nativeTarget != null;
    internal bool AirViewCovered { get; private set; }

    internal void SetFrozenBackdrop(bool frozen)
    {
        if (Visible)
            _capture.RenderTargetUpdateMode = frozen ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Always;
    }

    internal void Bind(Ocean sea, MaritimeLight air, Node station)
    {
        _sea = sea;
        _air = air;
        _capture = GetNode<SubViewport>("Capture");
        RenderingServer.ViewportSetDisable2D(_capture.GetViewportRid(), true);
        _camera = _capture.GetNode<Camera3D>("Camera");
        _fogHistory = _capture.GetNode<FogHistoryCamera>("FogHistory");
        _fogHistory.Bind(station);
        _composite = (ShaderMaterial)GetNode<ColorRect>("Split").Material;
        _composite.SetShaderParameter("water_view", _capture.GetTexture());
        if (!UnderwaterOpticsEffect.Supported) return;
        _optics = new UnderwaterOpticsEffect();
        _motes ??= new WaterMotes(this);
        TrackCaptureLights();
    }

    internal void Prepare(Camera3D eye, Godot.Environment water, CoastalWaterOptics.Medium medium, float eyeDepth)
    {
        var source = eye.GetViewport();
        ConfigureCaptureSize(source);
        water.VolumetricFogEnabled = false;
        ConfigureWaterCamera(eye, water, medium, eyeDepth);
        ConfigureCaptureShadows(source);
        _fogHistory.PrepareLighting(eye);
        _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void Draw(Camera3D eye, Contact contact, float seconds, Godot.Environment water, CoastalWaterOptics.Medium medium)
    {
        _previousDryEye = null;
        _sea.PublishSurfaceView(eye.GetCameraTransform().Origin, contact.Depths);
        AirViewCovered = contact.CoversView;
        bool native = UseNativeView(contact, seconds);
        ConfigureNativeFog(eye, water, native);
        ConfigureWaterCamera(eye, water, medium, contact.EyeDepth);
        _motes?.SetVisible(true);
        if (native)
        {
            DrawNative(eye);
            RetireIdleCapture(seconds);
            return;
        }
        DrawSplit(eye, contact);
    }

    private void DrawNative(Camera3D eye)
    {
        _airDrawSuspension.Resume();
        ParkSplit();
        _nativeTarget = eye.GetViewport();
        // Keep the gameplay camera current while the renderer reuses the root color and depth attachments.
        RenderingServer.ViewportAttachCamera(_nativeTarget.GetViewportRid(), _camera.GetCameraRid());
    }

    private void ConfigureNativeFog(Camera3D eye, Godot.Environment water, bool native)
    {
        if (native) _fogHistory.Restore();
        // The sky's first air frame needs its existing froxel attachments after the camera changes.
        bool keepGrid = native && UsesSpectralFog && CoastalSubmersion.ResolveAtmosphere(eye).VolumetricFogEnabled;
        _fogHistory.ExcludeAirFog(keepGrid);
        if (water.VolumetricFogEnabled != keepGrid) water.VolumetricFogEnabled = keepGrid;
    }

    private void DrawSplit(Camera3D eye, Contact contact)
    {
        RestoreNativeCamera();
        var source = eye.GetViewport();
        ConfigureCaptureSize(source);
        ConfigureCaptureShadows(source);
        if (contact.CoversView) DrawCoveredAir(eye, contact.EyeDepth);
        else DrawVisibleAir(eye);
        _composite.SetShaderParameter("corner_depth_m", contact.Depths);
        _splitIdleSeconds = 0f;
        if (_capture.RenderTargetUpdateMode != SubViewport.UpdateMode.Always)
            _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        if (!Visible) Show();
    }

    private bool UseNativeView(Contact contact, float seconds)
    {
        if (contact.CoversView && RendersFullResolution && contact.EyeDepth >= NativeExitMeters) return true;
        _coveredSeconds = contact.CoversView && contact.EyeDepth >= NativeEntryMeters ? _coveredSeconds + seconds : 0f;
        return _coveredSeconds >= SecondsBeforeNative;
    }

    private void DrawCoveredAir(Camera3D eye, float eyeDepth)
    {
        if (eyeDepth < NativeExitMeters || AirNeedsRefresh(eye))
        {
            RefreshAirView(eye);
            _fogHistory.Draw(eye);
        }
        else _airDrawSuspension.Suspend(eye.GetViewport());
    }

    private void DrawVisibleAir(Camera3D eye)
    {
        _fogHistory.Restore();
        RefreshAirView(eye);
    }

    internal bool DrawAir(Camera3D eye, float immersion, float seconds)
    {
        StopCapture();
        var origin = eye.GetCameraTransform().Origin;
        _sea.PublishSurfaceView(origin, -Vector4.One);
        var dryEye = new DryEye(origin.Y, immersion);
        bool approaching = _previousDryEye is { } previous && ApproachingWater(previous, dryEye, seconds);
        _previousDryEye = dryEye;
        bool nearSurface = immersion >= -PrepareAboveWaterMeters;
        if (nearSurface) _splitIdleSeconds = 0f;
        else RetireIdleCapture(seconds);
        return nearSurface && approaching && _capture.Size != TargetSize(eye.GetViewport());
    }

    private static bool ApproachingWater(DryEye previous, DryEye current, float seconds)
    {
        float descent = previous.Height - current.Height;
        float approach = current.Immersion - previous.Immersion;
        // A passing crest can close the gap while the eye is level or rising on dry ground.
        float closing = Mathf.Min(descent, approach);
        return seconds > 0f && closing > 0f && closing * PrepareLeadSeconds >= -current.Immersion * seconds;
    }

    private void RetireIdleCapture(float seconds)
    {
        if (_capture.Size == StandbySize && _capture.PositionalShadowAtlasSize == 0) return;
        _splitIdleSeconds += seconds;
        if (_splitIdleSeconds < CaptureStandbySeconds) return;
        // Disabling draws leaves the old attachments alive until the viewport is resized.
        _capture.Size = StandbySize;
        _capture.PositionalShadowAtlasSize = 0;
    }

    public void EndCapture()
    {
        _previousDryEye = null;
        StopCapture();
        _sea.ClearSurfaceView();
    }

    private void StopCapture()
    {
        RestoreNativeCamera();
        _fogHistory.ExcludeAirFog(false);
        _fogHistory.Restore();
        _airDrawSuspension.Resume();
        _lastAirTime = 0;
        _coveredSeconds = 0;
        AirViewCovered = false;
        ParkSplit();
        _motes?.SetVisible(false);
    }

    private void ParkSplit()
    {
        if (_capture.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled)
            _capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        if (Visible) Hide();
    }

    private void RestoreNativeCamera()
    {
        if (_nativeTarget == null) return;
        if (GodotObject.IsInstanceValid(_nativeTarget))
            RenderingServer.ViewportAttachCamera(_nativeTarget.GetViewportRid(), _nativeTarget.GetCamera3D()?.GetCameraRid() ?? default);
        _nativeTarget = null;
        _lastAirTime = 0;
    }

    public override void _ExitTree()
    {
        RestoreNativeCamera();
        _airDrawSuspension.Resume();
        if (_optics != null) StopTrackingCaptureLights();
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
        _airDrawSuspension.Resume();
        _lastAirPose = eye.GetCameraTransform();
        _lastProjection = eye.GetCameraProjection();
        _lastResolution = (Vector2I)eye.GetViewport().GetTexture().GetSize();
        _lastAirTime = Time.GetTicksMsec();
    }

    private static Vector2I TargetSize(Viewport source)
    {
        var size = source.GetTexture().GetSize();
        float pixelScale = Mathf.Sqrt(CapturePixelBudget / (size.X * size.Y));
        float scale = Mathf.Min(pixelScale, CaptureScale * Mathf.Min(1f, source.Scaling3DScale));
        return ((Vector2I)(size * scale).Floor()).Max(StandbySize);
    }

    private void ConfigureCaptureSize(Viewport source)
    {
        var size = TargetSize(source);
        if (_capture.Size != size) _capture.Size = size;
    }

    private void ConfigureCaptureShadows(Viewport source)
    {
        int shadows = Mathf.Min(source.PositionalShadowAtlasSize, MaxShadowAtlasSize);
        if (shadows > 0 && _optics != null && !NeedsPositionalShadows()) shadows = 0;
        if (_capture.PositionalShadowAtlasSize != shadows) _capture.PositionalShadowAtlasSize = shadows;
    }

    private void TrackCaptureLights()
    {
        var tree = GetTree();
        using var existing = (Godot.Collections.Array)tree.Root.FindChildren("*", "Light3D", true, false);
        foreach (var node in existing) RegisterCaptureLight((Node)node);
        tree.NodeAdded += RegisterCaptureLight;
        tree.NodeRemoved += UnregisterCaptureLight;
    }

    private void StopTrackingCaptureLights()
    {
        var tree = GetTree();
        tree.NodeAdded -= RegisterCaptureLight;
        tree.NodeRemoved -= UnregisterCaptureLight;
        _captureLights.Clear();
    }

    private void RegisterCaptureLight(Node node)
    {
        if (node is Light3D light and not DirectionalLight3D) _captureLights.Add(light);
    }

    private void UnregisterCaptureLight(Node node)
    {
        if (node is Light3D light) _captureLights.Remove(light);
    }

    private bool NeedsPositionalShadows()
    {
        if (_captureLights.Count > MaxCaptureShadowLightChecks) return true;
        if (_captureLights.Count == 0) return false;
        var world = _camera.GetWorld3D();
        var eye = _camera.GetCameraTransform().Origin;
        using var frustum = (Godot.Collections.Array)_camera.GetFrustum();
        foreach (var light in _captureLights)
        {
            if (!light.ShadowEnabled || !light.IsVisibleInTree() || (light.Layers & _camera.CullMask) == 0 ||
                light.GetWorld3D() != world) continue;
            if (OverlapsCaptureFrustum(light, eye, frustum)) return true;
        }
        return false;
    }

    private static bool OverlapsCaptureFrustum(Light3D light, Vector3 eye, Godot.Collections.Array frustum)
    {
        var pose = light.GetGlobalTransformInterpolated();
        float fade = light.DistanceFadeShadow + CaptureShadowFrustumMarginMeters;
        if (light.DistanceFadeEnabled && pose.Origin.DistanceSquaredTo(eye) > fade * fade) return false;

        if (light is OmniLight3D omni)
            return SphereConeOverlapsFrustum(frustum, pose.Origin, Vector3.Zero, omni.OmniRange, -1f, 0f);
        if (light is not SpotLight3D spot) return true;
        var (sine, cosine) = MathF.SinCos(Mathf.DegToRad(spot.SpotAngle));
        return SphereConeOverlapsFrustum(frustum, pose.Origin, -pose.Basis.Z.Normalized(), spot.SpotRange, cosine, sine);
    }

    private static bool SphereConeOverlapsFrustum(Godot.Collections.Array frustum, Vector3 origin,
        Vector3 direction, float range, float cosine, float sine)
    {
        for (int face = 0; face < frustum.Count; face++)
        {
            var plane = frustum[face].AsPlane();
            float towardFrustum = Mathf.Clamp(-plane.Normal.Dot(direction), -1f, 1f);
            // A spot cannot reach beyond the intersection of its angular cutoff and range sphere.
            float projection = towardFrustum >= cosine
                ? 1f
                : Mathf.Max(0f, towardFrustum * cosine + Mathf.Sqrt(1f - towardFrustum * towardFrustum) * sine);
            if (plane.DistanceTo(origin) > range * projection + CaptureShadowFrustumMarginMeters) return false;
        }
        return true;
    }

    private void ConfigureWaterCamera(Camera3D eye, Godot.Environment water,
        CoastalWaterOptics.Medium medium, float eyeDepth)
    {
        if (_capture.World3D != eye.GetWorld3D()) _capture.World3D = eye.GetWorld3D();
        if (_capture.GetCamera3D() != _camera) _camera.MakeCurrent();
        uint mask = eye.CullMask & ~(CoastalSubmersion.AirborneMask | ShoreSprayViewLayers.PrimaryMist);
        if (_motes != null) mask |= WaterMotes.Layer;
        if (_camera.CullMask != mask) _camera.CullMask = mask;
        if (_camera.Environment != water) _camera.Environment = water;
        float far = Mathf.Clamp(Mathf.Ceil(medium.FarDistance), eye.Near + 0.01f, eye.Far);
        AlignProjection(_camera, eye, far);
        if (_camera.Attributes != eye.Attributes) _camera.Attributes = eye.Attributes;
        var compositor = WaterCompositor(eye.Compositor ?? _air.Compositor, water.GetRid());
        if (_camera.Compositor != compositor) _camera.Compositor = compositor;
        if (_optics == null) return;
        var (direction, energy) = CoastalWaterOptics.RefractedSun(_air.Sun);
        float waveSeconds = _sea.VoyageWaveSeconds;
        var voyageOrigin = _sea.VoyageOriginOffset;
        _optics.Publish(new(water.GetRid(), medium, eyeDepth, direction, energy, waveSeconds, voyageOrigin));
        _motes.Observe(_camera.GlobalPosition, eyeDepth, waveSeconds, energy, voyageOrigin);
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
