using Godot;

public partial class SlabMistDensity : Node, ILanternMistDensity
{
    public float GridMix { get; set; } = 1;
    public float Depth { get; set; }
    public float Density { get; set; }
    public float SampleDensity(Vector3 worldPosition) => -worldPosition.Z > Depth ? Density : 0;
}
