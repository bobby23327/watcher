using Godot;
using System;

public partial class RoomShadowBatch : MeshInstance3D
{
    [Export] public NodePath[] Sources { get; set; } = [];

    public override void _Ready()
    {
        if (Mesh == null || CastShadow != ShadowCastingSetting.ShadowsOnly || Sources.Length == 0)
            throw new InvalidOperationException($"{GetPath()} requires a baked room shadow mesh and its sources.");
        var room = GetParent();
        var sources = Array.ConvertAll(Sources, room.GetNode<MeshInstance3D>);
        foreach (var source in sources)
            if (source.Mesh == null || !source.Visible || source.CastShadow != ShadowCastingSetting.On || source.Layers != Layers)
                throw new InvalidOperationException($"Rebake {GetPath()} after changing shadow source {source.GetPath()}.");
        foreach (var source in sources) source.CastShadow = ShadowCastingSetting.Off;
    }
}
