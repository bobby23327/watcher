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

    [Export] public Vector3 SurfaceNormal { get; set; }

    internal float RainIncidence(AirConditions air)
    {
        var local = SurfaceNormal.IsZeroApprox() ? (RainResponse == Response.Roof ? Vector3.Up : Vector3.Back) : SurfaceNormal.Normalized();
        var normal = Anchor != null ? Anchor.GlobalBasis * local : GlobalBasis * local;
        var velocity = new Vector3(air.Velocity.X, -Weather.RainFallSpeed, air.Velocity.Y);
        float windward = Mathf.Max(0, -normal.Normalized().Dot(velocity.Normalized()));
        return RainResponse == Response.Roof ? 0.55f + 0.45f * windward : 0.23f + 0.77f * windward;
    }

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
