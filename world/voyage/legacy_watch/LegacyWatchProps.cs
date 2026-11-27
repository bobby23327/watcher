using Godot;

public partial class LegacyWatchProps : Node3D, IVoyageBatchedScene
{
    private static readonly StringName Fixture = new("fixture_id");
    private static readonly StringName Interaction = new("watcher_interaction_anchor");
    private static readonly NodePath[] InstallBranches =
    [
        new("LighthouseSite"),
        new("Instruments/AcousticMirror"),
        new("Instruments/WeatherShelter"),
        new("Instruments/CalibrationNeedle"),
        new("Harbour"),
    ];

    public override void _EnterTree() => StripMainStationBindings();

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly()
    {
        // Clear main-station registration tags before any piece enters the tree.
        StripMainStationBindings();
        return new(this, InstallBranches, null);
    }

    private void StripMainStationBindings()
    {
        foreach (var node in FindChildren("*", "", true, false))
        {
            if (node.HasMeta(Fixture)) node.RemoveMeta(Fixture);
            if (node.IsInGroup(Interaction)) node.RemoveFromGroup(Interaction);
        }
    }
}
