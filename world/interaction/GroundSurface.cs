using Godot;
using System;

internal readonly record struct SurfaceHit(Node Collider, GodotObject Shape)
{
    internal Node MaterialSource => Shape as Node ?? Collider;

    internal static SurfaceHit FromRay(Godot.Collections.Dictionary hit)
        => FromCollider(hit["collider"].As<Node>(), hit["shape"].AsInt32());

    internal static SurfaceHit FromCollider(Node collider, int shapeIndex)
    {
        var shape = collider is CollisionObject3D body
            ? body.ShapeOwnerGetOwner(body.ShapeFindOwner(shapeIndex))
            : collider;
        return new(collider, shape);
    }
}

public enum SurfaceAcoustics { Stone, Wood, Sand }

[GlobalClass]
public partial class GroundSurface : Resource
{
    internal const string Metadata = "ground_surface";
    private static readonly StringName SurfaceMetadata = Metadata;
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
            if (!owner.HasMeta(SurfaceMetadata)) continue;
            surface = owner.GetMeta(SurfaceMetadata).AsGodotObject() as GroundSurface ??
                throw new InvalidOperationException($"Expected a GroundSurface on {owner.GetPath()}.");
            return true;
        }
        surface = default;
        return false;
    }
}
