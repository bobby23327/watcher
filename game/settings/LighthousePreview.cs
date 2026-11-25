using Godot;

public partial class LighthousePreview : SubViewport
{
    private TextureRect _surface;
    private Window _window;

    public override void _Ready()
    {
        _surface = GetNode<TextureRect>("%PreviewImage");
        _surface.Texture = GetTexture();
        _surface.Resized += ResizePreview;
        _window = GetWindow();
        _window.SizeChanged += ResizePreview;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_window)) _window.SizeChanged -= ResizePreview;
        if (IsInstanceValid(_surface)) _surface.Resized -= ResizePreview;
    }

    public void Frame(ObservationPoint point, Camera3D player, Compositor compositor)
    {
        World3D = player.GetWorld3D();
        var lens = GetNode<Camera3D>("Lens");
        lens.LookAtFromPosition(point.EyePosition(), point.TargetPosition());
        lens.Fov = point.FieldOfView;
        lens.Far = player.Far;
        lens.Compositor = compositor;
    }

    public void StartPreview()
    {
        SyncQuality();
        RenderTargetUpdateMode = UpdateMode.Always;
        ResizePreview();
    }

    public void SyncQuality()
    {
        var source = GetWindow();
        UseHdr2D = source.UseHdr2D;
        Scaling3DMode = source.Scaling3DMode;
        Scaling3DScale = source.Scaling3DScale;
        Msaa3D = source.Msaa3D;
        ScreenSpaceAA = source.ScreenSpaceAA;
    }

    public void StopPreview()
    {
        RenderTargetUpdateMode = UpdateMode.Disabled;
        Size = Vector2I.One * 2;
    }

    private void ResizePreview()
    {
        if (RenderTargetUpdateMode == UpdateMode.Disabled) return;
        var pixels = _surface.Size * _surface.GetGlobalTransformWithCanvas().Scale
            * GetWindow().GetFinalTransform().Scale;
        Size = (Vector2I)pixels.Round().Max(Vector2.One * 2);
    }
}
