using Godot;

[Tool]
public partial class PorchPuddle : MeshInstance3D
{
    private const float CaptureWidthMeters = 2.4f;
    private const float MaximumViewDistanceMeters = 24.0f;
    private const int CapturePixels = 256;
    private ShaderMaterial _surface;
    private PlanarReflection _capture;

    public override void _Ready()
    {
        _surface = (ShaderMaterial)MaterialOverride;
        _capture = GetNode<PlanarReflection>("PlanarReflection");
    }

    public override void _Process(double delta)
    {
        var observer = GetViewport().GetCamera3D();
        if (!IsVisibleInTree() || !GodotObject.IsInstanceValid(observer) || !InView(observer))
        {
            _capture.Disable(_surface);
            return;
        }
        _capture.UpdatePool(observer, _surface, GlobalPosition, CaptureWidthMeters, CapturePixels);
    }

    private bool InView(Camera3D observer)
    {
        if (observer.GlobalPosition.DistanceSquaredTo(GlobalPosition) > MaximumViewDistanceMeters * MaximumViewDistanceMeters)
            return false;
        foreach (var plane in observer.GetFrustum())
            if (plane.DistanceTo(GlobalPosition) > CaptureWidthMeters * 0.5f) return false;
        return true;
    }
}
