using Godot;

[GlobalClass]
public partial class TowerShelter : Marker3D
{
    [Export(PropertyHint.Range, "0.1,25.0,0.05,suffix:m")]
    public float InnerRadius { get; set; } = 3.38f;
    [Export(PropertyHint.Range, "0.1,30.0,0.05,suffix:m")]
    public float RoofHeight { get; set; } = 15.6f;

    public bool Encloses(Vector3 eye)
    {
        var localEye = ToLocal(eye);
        return localEye.Y >= 0.0f && localEye.Y < RoofHeight && new Vector2(localEye.X, localEye.Z).LengthSquared() < InnerRadius * InnerRadius;
    }
}
