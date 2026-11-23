using Godot;

[Tool]
public partial class PorchPuddle : MeshInstance3D
{
    private const float CaptureWidthMeters = 2.4f;
    private const float FadeStartMeters = 15.0f;
    private const float MaximumViewDistanceMeters = 18.0f;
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
        if (!IsVisibleInTree() || !GodotObject.IsInstanceValid(observer))
        {
            _capture.Disable(_surface);
            return;
        }
        var distance = observer.GlobalPosition.DistanceTo(GlobalPosition);
        var weight = 1.0f - Mathf.SmoothStep(FadeStartMeters, MaximumViewDistanceMeters, distance);
        if (weight <= 0.0f || !InView(observer)) _capture.Disable(_surface);
        else _capture.UpdatePool(observer, _surface, GlobalPosition, CaptureWidthMeters, CapturePixels, weight);
    }

    private bool InView(Camera3D observer)
    {
        foreach (var plane in observer.GetFrustum())
            if (plane.DistanceTo(GlobalPosition) > CaptureWidthMeters * 0.5f) return false;
        return true;
    }
}
