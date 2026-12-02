using Godot;

internal readonly record struct SupplyTargetHit(CollisionObject3D Collider, Vector3 Point);

internal static class SupplyTargetRay
{
    internal const uint PickupLayer = 1u << 19;

    internal static bool TryHit(PatrolPlayer player, float range, out SupplyTargetHit target, uint extraLayer = 0)
    {
        var eye = player.Lens.GetCameraTransform();
        var exclude = new Godot.Collections.Array<Rid> { player.GetRid() };
        using var nativeExclude = (Godot.Collections.Array)exclude;
        using var query = PhysicsRayQueryParameters3D.Create(
            eye.Origin, eye.Origin - eye.Basis.Z * range, player.CollisionMask | extraLayer, exclude);
        query.HitFromInside = true;
        using var hit = player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0 && hit["collider"].AsGodotObject() is CollisionObject3D collider)
        {
            target = new(collider, hit["position"].AsVector3());
            return true;
        }
        target = default;
        return false;
    }
}
