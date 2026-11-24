using Godot;

public interface IPlayerContactReceiver
{
    void OnPlayerContact(PlayerContact contact);
}

public readonly record struct PlayerContact(Vector3 Position, Vector3 Normal, Vector3 RelativeVelocity)
{
    internal static void Dispatch(KinematicCollision3D slide, Vector3 incoming)
    {
        for (int i = 0; i < slide.GetCollisionCount(); i++)
        {
            var receiver = slide.GetColliderShape(i) as IPlayerContactReceiver
                ?? slide.GetCollider(i) as IPlayerContactReceiver;
            receiver?.OnPlayerContact(new PlayerContact(slide.GetPosition(i), slide.GetNormal(i),
                incoming - slide.GetColliderVelocity(i)));
        }
    }
}
