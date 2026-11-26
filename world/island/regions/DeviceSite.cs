using Godot;

[Tool]
public partial class DeviceSite : Marker3D
{
    public const float OperationClearance = 1.2f;

    public enum GroundFinish { Bedrock, Masonry }

    [Export] public Vector2 Footprint { get; set; }
    [Export] public GroundFinish Finish { get; set; }

    public Vector2 ClearSpan => Footprint + Vector2.One * (2 * OperationClearance);
}
