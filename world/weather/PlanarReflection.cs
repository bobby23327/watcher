using Godot;

[Tool]
public partial class PlanarReflection : SubViewport
{
    public const float MinimumReflection = 0.02f;
    public const float ReflectionScale = 0.5f;
    private Camera3D _mirror;

    public override void _Ready()
    {
        _mirror = GetNode<Camera3D>("MirrorCamera");
    }

    public void UpdateFrom(Camera3D observer, ShaderMaterial surface, float amount)
    {
        var active = GodotObject.IsInstanceValid(observer) && amount > MinimumReflection;
        if (!active || observer.GlobalPosition.Y < 0.05f)
        {
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            surface.SetShaderParameter("mirror_visibility", 0.0f);
            return;
        }
        var target = GetParent().GetViewport();
        Size = ((Vector2I)(target.GetVisibleRect().Size * ReflectionScale).Ceil()).Max(new Vector2I(2, 2));
        if (World3D != target.FindWorld3D())
        {
            World3D = target.FindWorld3D();
        }
        UpdateCamera(observer);
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        var clipFromWorld = _mirror.GetCameraProjection() * new Projection(_mirror.GlobalTransform.AffineInverse());
        surface.SetShaderParameter("mirror_view", GetTexture());
        surface.SetShaderParameter("mirror_projection", clipFromWorld);
        surface.SetShaderParameter("mirror_visibility", amount);
    }

    private void UpdateCamera(Camera3D observer)
    {
        var origin = observer.GlobalPosition;
        origin.Y = -origin.Y;
        var forward = -observer.GlobalBasis.Z;
        var up = observer.GlobalBasis.Y;
        forward.Y = -forward.Y;
        up.Y = -up.Y;
        _mirror.Fov = observer.Fov;
        _mirror.Near = observer.Near;
        _mirror.Far = observer.Far;
        _mirror.KeepAspect = observer.KeepAspect;
        _mirror.LookAtFromPosition(origin, origin + forward, up);
    }
}
