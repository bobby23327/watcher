using Godot;

[GlobalClass]
public partial class TerrainSkylightData : Resource
{
    [Export] public Texture2D VisibilityAtlas { get; set; }
    [Export] public Godot.Collections.Dictionary<NodePath, Rect2> Charts { get; set; } = new();
    [Export] public Godot.Collections.Dictionary<NodePath, ArrayMesh> UnwrappedMeshes { get; set; } = new();
}
