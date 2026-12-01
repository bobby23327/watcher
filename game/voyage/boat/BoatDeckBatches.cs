using Godot;
using System;

public partial class BoatDeckBatches : Node3D
{
    [Export] public NodePath[] ShadowSources { get; set; } = [];
    [Export] public Godot.Collections.Dictionary<NodePath, NodePath> Attachments { get; set; } = new();

    public override void _Ready()
    {
        var deck = GetParent<Node3D>();
        var shadowSources = Array.ConvertAll(ShadowSources, deck.GetNode<MeshInstance3D>);
        foreach (var source in shadowSources)
            if (source.Mesh == null || source.CastShadow != GeometryInstance3D.ShadowCastingSetting.On || source.Layers != 1)
                throw new InvalidOperationException($"Rebake {GetPath()} after changing {source.GetPath()}.");
        foreach (var attachment in Attachments)
            GetNode<MeshInstance3D>(attachment.Key).Reparent(deck.GetNode<Node3D>(attachment.Value), false);
        foreach (var source in shadowSources)
            source.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }
}
