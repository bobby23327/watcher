using Godot;

[GlobalClass]
public partial class DebugLocationMarker : Marker3D
{
    [Export] public string LocationId { get; set; } = "";
    [Export] public string Title { get; set; } = "";

    private DebugLocationRegistry _registry;
    private string _registeredId;

    public override void _EnterTree()
    {
        if (!OS.IsDebugBuild()) return;
        var registry = FindRegistry();
        if (registry == null) return;
        registry.Register(new(LocationId, Title, () => GlobalTransform.Orthonormalized()));
        _registry = registry;
        _registeredId = LocationId;
    }

    public override void _ExitTree()
    {
        if (_registry == null) return;
        _registry.Unregister(_registeredId);
        _registry = null;
    }

    private DebugLocationRegistry FindRegistry()
    {
        for (var node = GetParent(); node != null; node = node.GetParent())
            if (node is Main main) return main.DebugLocations;
        return null;
    }
}
