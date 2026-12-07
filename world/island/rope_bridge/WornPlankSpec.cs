using Godot;

[Tool]
[GlobalClass]
public partial class WornPlankSpec : Resource
{
    private int _bay;
    private int _plank;

    [Export] public int Bay
    {
        get => _bay;
        set
        {
            if (_bay == value) return;
            _bay = value;
            EmitChanged();
        }
    }

    [Export] public int Plank
    {
        get => _plank;
        set
        {
            if (_plank == value) return;
            _plank = value;
            EmitChanged();
        }
    }
}
