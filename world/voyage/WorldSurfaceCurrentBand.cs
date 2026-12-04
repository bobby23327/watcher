using Godot;

[GlobalClass]
public partial class WorldSurfaceCurrentBand : Resource
{
    [Export] public Rect2 Bounds { get; set; }
    [Export] public Rect2 StormSource { get; set; }
    [Export] public Vector2 Residual { get; set; }
    [Export] public Vector2 Flood { get; set; }
    [Export] public float FloodLagHours { get; set; }
}
