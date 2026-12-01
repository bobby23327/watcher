using Godot;
using System;

[Tool]
public partial class PlanarReflection : SubViewport
{
    private const float MinimumReflection = 0.02f;
    private const float MinimumEyeHeight = 0.05f;
    private const uint ReflectingSurfaces = 1u << 19;
    private readonly CaptureLighting _radiance = new();
    private bool _hasCapture;
    private Camera3D _mirror;
    private CloudRenderEffect _cloudRenderer;
    private Rid _cloudEnvironment;
    internal bool RetainInactiveAttachments { get; set; }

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

    public void UpdatePool(Camera3D observer, ShaderMaterial surface, Vector3 center, float width, int pixels, float weight = 1.0f)
    {
        if (!CanCapture(observer, weight, center.Y))
        {
            Disable(surface);
            return;
        }
        Draw(observer, surface, weight, center, width, new Vector2I(pixels, pixels));
    }

    public void Disable(ShaderMaterial surface)
    {
        if (!_hasCapture) return;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        surface.SetShaderParameter("mirror_visibility", 0.0f);
        if (!RetainInactiveAttachments) Size = Vector2I.One * 2;
        _hasCapture = false;
    }

    private static bool CanCapture(Camera3D observer, float amount, float planeHeight)
    {
        return amount > MinimumReflection && GodotObject.IsInstanceValid(observer)
            && observer.Projection != Camera3D.ProjectionType.Orthogonal
            && observer.GetCameraTransform().Origin.Y > planeHeight + MinimumEyeHeight;
    }

    private void Draw(Camera3D observer, ShaderMaterial surface, float amount, Vector3 center,
        float depth, Vector2I target)
    {
        if (!(float.IsFinite(depth) && depth > 0)) throw new ArgumentOutOfRangeException(nameof(depth));
        if (target.X < 1 || target.Y < 1) throw new ArgumentOutOfRangeException(nameof(target));
        var size = target.Max(Vector2I.One * 2);
        if (Size != size) Size = size;
        var world = observer.GetWorld3D();
        if (World3D != world)
            World3D = world;
        ApplyCaptureEnvironment(_radiance.GetFor(observer));
        uint cullMask = observer.CullMask & ~ReflectingSurfaces;
        if (_mirror.CullMask != cullMask) _mirror.CullMask = cullMask;
        SetAperture(observer, center, depth);
        if (!_hasCapture)
        {
            RenderTargetUpdateMode = UpdateMode.Always;
            surface.SetShaderParameter("mirror_view", GetTexture());
            _hasCapture = true;
        }
        var projection = _mirror.GetCameraProjection() * new Projection(_mirror.GetCameraTransform().AffineInverse());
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

    private void SetAperture(Camera3D observer, Vector3 center, float depth)
    {
        var eye = observer.GetCameraTransform().Origin;
        var height = eye.Y - center.Y;
        eye.Y = center.Y - height;
        // A near plane exactly on the water rejects submerged terrain even when the virtual eye is buried below it.
        _mirror.LookAtFromPosition(eye, eye + Vector3.Up, Vector3.Forward);
        var localCenter = _mirror.ToLocal(center);
        _mirror.SetFrustum(depth, new Vector2(localCenter.X, localCenter.Y), height, observer.Far + height);
    }
}
