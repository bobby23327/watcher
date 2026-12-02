using Godot;

[GlobalClass]
public partial class SupplyDropOption : Resource
{
    [Export] public string ItemId { get; set; } = "";
    [Export] public PackedScene Pickup { get; set; }
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int Weight { get; set; } = 1;
}
