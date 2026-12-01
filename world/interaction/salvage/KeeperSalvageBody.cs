using Godot;
using System;

internal partial class KeeperSalvageBody : ShoreBody
{
    private Vector3 _center;
    private BoxShape3D _shape;
    internal HandheldItem Item { get; private set; }

    internal static KeeperSalvageBody Prepare(HandheldItem item, uint collisionMask)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.CanDropAsSalvage || !item.IsInsideTree())
            throw new ArgumentException("Salvage must have a live, authored model.", nameof(item));
        var bounds = BoundsOf(item);
        return new KeeperSalvageBody
        {
            _center = bounds.GetCenter(), _shape = new BoxShape3D { Size = bounds.Size },
            HalfSize = bounds.Size * .5f, Response = new FlotationProfile(),
            CollisionLayer = 0, CollisionMask = collisionMask, ContinuousCd = true, Freeze = true,
        };
    }

    private static Aabb BoundsOf(HandheldItem item)
    {
        var inverse = item.GlobalTransform.AffineInverse();
        Aabb? bounds = null;
        foreach (var child in item.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            var mesh = (MeshInstance3D)child;
            if (mesh.Mesh == null) continue;
            var candidate = (inverse * mesh.GlobalTransform) * mesh.GetAabb();
            bounds = bounds.HasValue ? bounds.Value.Merge(candidate) : candidate;
        }
        if (bounds is not { } result || !result.Size.IsFinite() || result.Size[(int)result.Size.MinAxisIndex()] <= 0f)
            throw new InvalidOperationException($"{item.DisplayLabel} has no valid salvage collision bounds.");
        return result;
    }

    internal Transform3D FromItemPose(Transform3D pose) => pose.TranslatedLocal(_center);

    internal bool CanPlace(PhysicsDirectSpaceState3D space, Transform3D pose, Rid player)
    {
        using var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _shape, Transform = pose, CollisionMask = CollisionMask, Exclude = [player],
        };
        return space.IntersectShape(query, 1).Count == 0;
    }

    internal void Receive(HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Item != null || item.GetParent() != null)
            throw new InvalidOperationException("Dropped salvage must transfer from exactly one owner.");
        Item = item;
        item.TopLevel = false;
        item.Transform = new Transform3D(Basis.Identity, -_center);
        AddChild(item);
        item.ResetPhysicsInterpolation();
    }

    public override void _Ready()
    {
        base._Ready();
        AddChild(new CollisionShape3D { Shape = _shape });
    }

    internal HandheldItem Release()
    {
        var item = Item ?? throw new InvalidOperationException("A salvage body cannot release twice.");
        var pose = item.GlobalTransform;
        RemoveChild(item);
        Item = null;
        item.Transform = pose;
        return item;
    }
}
