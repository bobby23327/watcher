using Godot;

[GlobalClass]
public partial class RainFinish : Resource
{
    [Export(PropertyHint.Range, "0,1,0.01")] public float Absorbency { get; set; }
    [Export] public Texture2D[] Pigments { get; set; } = [];
}
