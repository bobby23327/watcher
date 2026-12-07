using Godot;
using Watcher.Domain.Bridges;

[Tool]
[GlobalClass]
public partial class HandrailBreakSpec : Resource
{
    private float _position;
    private HandrailSide _side;

    [Export(PropertyHint.Range, "0,1,0.01")]
    public float Position
    {
        get => _position;
        set
        {
            if (_position == value) return;
            _position = value;
            EmitChanged();
        }
    }

    [Export] public HandrailSide Side
    {
        get => _side;
        set
        {
            if (_side == value) return;
            _side = value;
            EmitChanged();
        }
    }
}
