using Godot;
using Watcher.Domain.Bridges;

[Tool]
[GlobalClass]
public partial class HandrailBreakSpec : Resource
{
    [Export(PropertyHint.Range, "0,1,0.01")] public float Position { get; set; }
    [Export] public HandrailSide Side { get; set; }
}
