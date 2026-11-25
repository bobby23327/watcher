using Godot;
using System;

[GlobalClass]
public partial class RainAudioEmitter : AudioStreamPlayer3D
{
    public enum Response { Direct, Stone, Timber, Sand, Pool, Drip, Glass, Roof, Sea }
    [Export] public Response RainResponse { get; set; }
    [Export] public float FullRainGainDb { get; set; }
    [Export] public Node3D Anchor { get; set; }
    [Export] public Vector3 AnchorOffset { get; set; }

    internal void Validate()
    {
        if (Stream == null || !Enum.IsDefined(RainResponse) || !float.IsFinite(FullRainGainDb) || MaxDistance <= 0)
            throw new InvalidOperationException($"Invalid rain emitter at {GetPath()}.");
        if (Anchor != null && !GodotObject.IsInstanceValid(Anchor))
            throw new InvalidOperationException($"Rain emitter anchor was freed at {GetPath()}.");
    }

    internal void FollowAnchor()
    {
        if (Anchor != null && GodotObject.IsInstanceValid(Anchor) && Anchor.IsInsideTree())
            GlobalPosition = Anchor.ToGlobal(AnchorOffset);
    }

    internal bool IsActive => IsVisibleInTree() && (Anchor == null ||
        (GodotObject.IsInstanceValid(Anchor) && Anchor.IsInsideTree() && Anchor.IsVisibleInTree()));
}
