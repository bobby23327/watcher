using Godot;

internal sealed class ShoreSprayExposure
{
    private readonly CameraAttributesPractical _practical = new();
    private CameraAttributesPhysical _physical;
    private Rid _bound;

    internal void Apply(Camera3D eye, Camera3D capture)
    {
        var source = eye.Attributes ?? eye.GetWorld3D().CameraAttributes;
        CameraAttributes lens = source is CameraAttributesPhysical physical ? PhysicalExposure(physical) : _practical;
        if (source != null)
        {
            if (lens.ExposureSensitivity != source.ExposureSensitivity) lens.ExposureSensitivity = source.ExposureSensitivity;
            if (lens.ExposureMultiplier != source.ExposureMultiplier) lens.ExposureMultiplier = source.ExposureMultiplier;
        }
        Rid attributes = source == null ? default : lens.GetRid();
        if (attributes == _bound) return;
        // A physical resource on Camera3D also overrides its projection. World-level exposure must not change the copied frustum.
        RenderingServer.CameraSetCameraAttributes(capture.GetCameraRid(), attributes);
        _bound = attributes;
    }

    private CameraAttributesPhysical PhysicalExposure(CameraAttributesPhysical source)
    {
        bool firstUse = _physical == null;
        _physical ??= new CameraAttributesPhysical();
        bool apertureChanged = _physical.ExposureAperture != source.ExposureAperture;
        if (apertureChanged) _physical.ExposureAperture = source.ExposureAperture;
        if (_physical.ExposureShutterSpeed != source.ExposureShutterSpeed)
            _physical.ExposureShutterSpeed = source.ExposureShutterSpeed;
        // Godot recomputes optical DoF when an aperture changes. Only the composited main scene passes through the lens.
        if (firstUse || apertureChanged)
            RenderingServer.CameraAttributesSetDofBlur(_physical.GetRid(), false, 0, 0, false, 0, 0, 0);
        return _physical;
    }
}
