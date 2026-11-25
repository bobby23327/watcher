using Godot;
using System;

internal readonly record struct SurfaceHit(Node Collider, GodotObject Shape)
{
    internal Node MaterialSource => Shape as Node ?? Collider;

    internal static SurfaceHit FromRay(Godot.Collections.Dictionary hit)
    {
        var collider = hit["collider"].As<Node>();
        var shape = collider is CollisionObject3D body
            ? body.ShapeOwnerGetOwner(body.ShapeFindOwner(hit["shape"].AsInt32()))
            : collider;
        return new(collider, shape);
    }
}

public enum SurfaceAcoustics { Stone, Wood, Sand }

[GlobalClass]
public partial class GroundSurface : Resource
{
    internal const string Metadata = "ground_surface";
    [Export] public SurfaceAcoustics Acoustics { get; set; }
    [Export] public bool SupportsStranding { get; set; }

    public static SurfaceAcoustics AcousticsAt(Node collider) =>
        TryResolve(collider, out var surface) ? surface.Acoustics : SurfaceAcoustics.Stone;

    public static bool SupportsCargo(Node collider) =>
        TryResolve(collider, out var surface) && surface.SupportsStranding;

    private static bool TryResolve(Node collider, out GroundSurface surface)
    {
        ArgumentNullException.ThrowIfNull(collider);
        for (var owner = collider; owner != null; owner = owner.GetParent())
        {
            if (!owner.HasMeta(Metadata)) continue;
            surface = owner.GetMeta(Metadata).AsGodotObject() as GroundSurface ??
                throw new InvalidOperationException($"Expected a GroundSurface on {owner.GetPath()}.");
            return true;
        }
        surface = default;
        return false;
    }
}
