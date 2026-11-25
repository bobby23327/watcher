using Godot;

public interface IPlayerContactReceiver
{
    void OnPlayerContact(PlayerContact contact);
}

public readonly record struct PlayerContact(Vector3 Position, Vector3 Normal, Vector3 RelativeVelocity,
    CharacterBody3D Actor, GodotObject ColliderShape, bool IsLanding)
{
    internal static void Dispatch(CharacterBody3D actor, KinematicCollision3D slide, Vector3 incoming, ref FootContact? landing)
    {
        for (int i = 0; i < slide.GetCollisionCount(); i++)
        {
            var shape = slide.GetColliderShape(i);
            var collider = slide.GetCollider(i);
            var normal = slide.GetNormal(i);
            bool supportsLanding = landing is { } floor && floor.Collider == collider && floor.Shape == shape
                && FootContacts.IsFloor(actor, normal);
            if (supportsLanding) landing = null;
            var receiver = shape as IPlayerContactReceiver ?? collider as IPlayerContactReceiver;
            receiver?.OnPlayerContact(new PlayerContact(slide.GetPosition(i), normal,
                incoming - slide.GetColliderVelocity(i), actor, shape, supportsLanding));
        }
    }
}
