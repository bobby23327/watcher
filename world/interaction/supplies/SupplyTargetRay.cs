using Godot;

internal readonly record struct SupplyTargetHit(CollisionObject3D Collider, Vector3 Point);

internal static class SupplyTargetRay
{
    internal const uint PickupLayer = 1u << 19;

    internal static bool TryHit(PatrolPlayer player, float range, out SupplyTargetHit target, uint extraLayer = 0)
    {
        var eye = player.Lens.GetCameraTransform();
        using var hit = InteractionRay.Cast(player, eye.Origin, eye.Origin - eye.Basis.Z * range,
            hitFromInside: true, extraLayer: extraLayer);
        if (hit.Count > 0 && hit["collider"].AsGodotObject() is CollisionObject3D collider)
        {
            target = new(collider, hit["position"].AsVector3());
            return true;
        }
        target = default;
        return false;
    }
}
