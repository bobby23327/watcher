using Godot;

public partial class LegacyWatchProps : Node3D
{
    private static readonly StringName Fixture = new("fixture_id");
    private static readonly StringName Interaction = new("watcher_interaction_anchor");

    public override void _EnterTree()
    {
        foreach (var node in FindChildren("*", "", true, false))
        {
            if (node.HasMeta(Fixture)) node.RemoveMeta(Fixture);
            if (node.IsInGroup(Interaction)) node.RemoveFromGroup(Interaction);
        }
    }
}
