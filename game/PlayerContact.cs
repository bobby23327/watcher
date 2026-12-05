using Godot;
using System.Collections.Generic;

public interface IPlayerContactReceiver
{
    void OnPlayerContact(PlayerContact contact);
}

public readonly record struct PlayerContact(Vector3 Position, Vector3 Normal, Vector3 RelativeVelocity,
    CharacterBody3D Actor, GodotObject ColliderShape, bool IsLanding)
{
    internal readonly record struct Pending(PlayerContact Contact, GodotObject Collider, IPlayerContactReceiver Receiver, bool IsFloor)
    {
        internal void Dispatch(ref FootContact? landing)
        {
            bool isLanding = IsFloor && landing is { } floor && floor.Collider == Collider && floor.Shape == Contact.ColliderShape;
            if (isLanding) landing = null;
            Receiver.OnPlayerContact(Contact with { IsLanding = isLanding });
        }
    }

    internal struct MoveSweep(CharacterBody3D actor, Vector3 incoming, bool findFloor, bool measureImpact)
    {
        private readonly Vector3 _up = actor.UpDirection;
        private readonly float _floorDot = Mathf.Cos(actor.FloorMaxAngle);
        private float _best = -1f;
        private FootContact _floor;
        internal FootContact? Floor => _best >= 0f ? _floor : null;
        internal float Impact { get; private set; }

        internal void Read(KinematicCollision3D slide, List<Pending> contacts)
        {
            for (int i = 0, count = slide.GetCollisionCount(); i < count; i++)
            {
                var normal = slide.GetNormal(i);
                float alignment = normal.Dot(_up);
                bool isFloor = alignment >= _floorDot;
                var shape = slide.GetColliderShape(i);
                var collider = slide.GetCollider(i);
                var receiver = shape as IPlayerContactReceiver ?? collider as IPlayerContactReceiver;
                bool best = findFloor && isFloor && alignment > _best;
                var point = best || receiver != null ? slide.GetPosition(i) : default;
                if (best)
                {
                    _best = alignment;
                    _floor = new((Node)collider, shape, point, normal);
                }
                bool impact = measureImpact && isFloor;
                if (!impact && receiver == null) continue;
                var relative = incoming - slide.GetColliderVelocity(i);
                if (impact) Impact = Mathf.Max(Impact, -relative.Dot(normal));
                if (receiver != null)
                    contacts.Add(new(new PlayerContact(point, normal, relative, actor, shape, false), collider, receiver, isFloor));
            }
        }
    }
}
