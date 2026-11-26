using Godot;
using System;

[Tool]
public partial class PlanarReflection : SubViewport
{
    private const float HiddenBufferRetentionSeconds = 0.55f;
    private const float MinimumReflection = 0.02f;
    private const float SeaCaptureScale = 0.5f;
    private const float MinimumEyeHeight = 0.05f;
    private const float SeaCaptureDepthPerEyeHeight = 26.0f;
    private const float MinimumSeaCaptureMeters = 72.0f;
    private const float ForwardCaptureOffset = 0.36f;
    private const float OverheadCaptureDepthPerEyeHeight = 4.0f;
    private const float OverheadTiltStart = 0.15f;
    private const float HorizonTiltEnd = 0.85f;
    private const uint ReflectingSurfaces = 1u << 19;
    private readonly CaptureLighting _radiance = new();
    private bool _hasCapture;
    private float _hiddenSeconds;
    private Camera3D _mirror;
    private CloudRenderEffect _cloudRenderer;
    private Rid _cloudEnvironment;

    public override void _Ready()
    {
        _mirror = GetNode<Camera3D>("MirrorCamera");
        // The reflected observer already includes this render frame's interpolated eye position.
        _mirror.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        UseHdr2D = true;
        DebugDraw = DebugDrawEnum.InternalBuffer;
        _mirror.Attributes = new CameraAttributesPractical();
        _mirror.KeepAspect = Camera3D.KeepAspectEnum.Height;
    }

    public void UpdateFrom(Camera3D observer, ShaderMaterial surface, float amount, float planeHeight = 0f)
    {
        if (!CanCapture(observer, amount, planeHeight))
        {
            Disable(surface);
            return;
        }
        var eye = observer.GetCameraTransform().Origin;
        var horizonWeight = Mathf.SmoothStep(OverheadTiltStart, HorizonTiltEnd, 1.0f - observer.GlobalBasis.Z.Y);
        float eyeHeight = eye.Y - planeHeight;
        var depth = Mathf.Lerp(eyeHeight * OverheadCaptureDepthPerEyeHeight, Mathf.Max(MinimumSeaCaptureMeters, eyeHeight * SeaCaptureDepthPerEyeHeight), horizonWeight);
        var heading = SeaHeading(observer);
        var center = new Vector3(eye.X, planeHeight, eye.Z) + heading * (depth * ForwardCaptureOffset * horizonWeight);
        var target = (Vector2I)((Vector2)observer.GetViewport().GetTexture().GetSize() * SeaCaptureScale).Ceil();
        Draw(observer, surface, amount, center, heading, depth, target);
        surface.SetShaderParameter("sea_mirror_height", planeHeight);
    }

    public void UpdatePool(Camera3D observer, ShaderMaterial surface, Vector3 center, float width, int pixels, float weight = 1.0f)
    {
        if (!CanCapture(observer, weight, center.Y))
        {
            Disable(surface);
            return;
        }
        Draw(observer, surface, weight, center, Vector3.Forward, width, new Vector2I(pixels, pixels));
    }

    public void SuspendBehindGround(ShaderMaterial surface, float delta)
    {
        if (!_hasCapture) return;
        // Brief dips across step edges can reuse the last projected image without reallocating GPU buffers.
        RenderTargetUpdateMode = UpdateMode.Disabled;
        _hiddenSeconds += delta;
        if (_hiddenSeconds >= HiddenBufferRetentionSeconds) Disable(surface);
    }

    public void Disable(ShaderMaterial surface)
    {
        if (!_hasCapture) return;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        surface.SetShaderParameter("mirror_visibility", 0.0f);
        Size = Vector2I.One * 2;
        _hasCapture = false;
    }

    private static bool CanCapture(Camera3D observer, float amount, float planeHeight)
    {
        return amount > MinimumReflection && GodotObject.IsInstanceValid(observer)
            && observer.Projection != Camera3D.ProjectionType.Orthogonal
            && observer.GetCameraTransform().Origin.Y > planeHeight + MinimumEyeHeight;
    }

    private static Vector3 SeaHeading(Camera3D observer)
    {
        var forward = (-observer.GlobalBasis.Z).Slide(Vector3.Up);
        return forward.LengthSquared() > Mathf.Epsilon ? forward.Normalized() : Vector3.Forward;
    }

    private void Draw(Camera3D observer, ShaderMaterial surface, float amount, Vector3 center,
        Vector3 heading, float depth, Vector2I target)
    {
        if (!(float.IsFinite(depth) && depth > 0)) throw new ArgumentOutOfRangeException(nameof(depth));
        if (target.X < 1 || target.Y < 1) throw new ArgumentOutOfRangeException(nameof(target));
        Size = target.Max(Vector2I.One * 2);
        var world = observer.GetWorld3D();
        if (World3D != world)
            World3D = world;
        ApplyCaptureEnvironment(_radiance.GetFor(observer));
        _mirror.CullMask = observer.CullMask & ~ReflectingSurfaces;
        SetAperture(observer, center, heading, depth);
        _hiddenSeconds = 0.0f;
        _hasCapture = true;
        RenderTargetUpdateMode = UpdateMode.Always;
        var projection = _mirror.GetCameraProjection() * new Projection(_mirror.GetCameraTransform().AffineInverse());
        surface.SetShaderParameter("mirror_view", GetTexture());
        surface.SetShaderParameter("mirror_projection", projection);
        surface.SetShaderParameter("mirror_eye", _mirror.GlobalPosition);
        surface.SetShaderParameter("mirror_visibility", amount);
    }

    private void ApplyCaptureEnvironment(Godot.Environment environment)
    {
        var renderer = MaritimeLight.RendererFor(environment);
        if (_mirror.Environment == environment && _cloudRenderer == renderer) return;
        _cloudRenderer?.SetReflection(_cloudEnvironment, default);
        _mirror.Environment = environment;
        _cloudRenderer = renderer;
        _cloudEnvironment = environment?.GetRid() ?? default;
        _cloudRenderer?.SetReflection(default, _cloudEnvironment);
        _mirror.Compositor = _cloudRenderer == null ? null : new Compositor { CompositorEffects = [_cloudRenderer] };
    }

    public override void _ExitTree()
    {
        _cloudRenderer?.SetReflection(_cloudEnvironment, default);
        _cloudEnvironment = default;
        _cloudRenderer = null;
    }

    private void SetAperture(Camera3D observer, Vector3 center, Vector3 heading, float depth)
    {
        var eye = observer.GetCameraTransform().Origin;
        var height = eye.Y - center.Y;
        eye.Y = center.Y - height;
        // A near plane exactly on the water rejects submerged terrain even when the virtual eye is buried below it.
        _mirror.LookAtFromPosition(eye, eye + Vector3.Up, heading);
        var localCenter = _mirror.ToLocal(center);
        _mirror.SetFrustum(depth, new Vector2(localCenter.X, localCenter.Y), height, observer.Far + height);
    }
}
