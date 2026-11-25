using Godot;

[Tool]
[GlobalClass]
public partial class WornPlankSpec : Resource
{
    [Export] public int Bay { get; set; }
    [Export] public int Plank { get; set; }
}
