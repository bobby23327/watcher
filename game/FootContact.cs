using Godot;
using System;
using Watcher.Domain.Locomotion;

public readonly record struct Footfall(Node Collider, Vector3 Position, Vector3 Forward, bool Left, float Pace);
internal readonly record struct FootContact(Node Collider, GodotObject Shape, Vector3 Position, Vector3 Normal);
internal readonly record struct AudibleStride(Stride Stride, SurfaceAcoustics Ground, float WaterDepth);

internal interface IFootfallReceiver
{
    void OnFootfall(Footfall foot);
}

internal interface IWeightBearingActor
{
    bool BearsWeight { get; }
}

internal interface IFloorLoadReceiver
{
    bool AcceptsWeight(GodotObject shape);
    void AddRider(CharacterBody3D actor);
    void RemoveRider(CharacterBody3D actor);
}

internal static class FootContacts
{
    private const float AboveSole = 0.28f, BelowSole = 0.58f;
    private const float SoleReach = 0.20f, FootOffset = 0.10f;

    internal static bool TrySample(CharacterBody3D body, bool left, out FootContact contact, out SurfaceAcoustics ground)
    {
        var feet = body.GlobalPosition + body.GlobalBasis.X * (left ? -FootOffset : FootOffset);
        var up = body.UpDirection;
        if (TryRay(body, feet, out contact))
        {
            ground = GroundSurface.AcousticsAt(contact.Shape as Node ?? contact.Collider);
            return Math.Abs((feet - contact.Position).Dot(up)) <= SoleReach && IsFloor(body, contact.Normal);
        }
        ground = TryFloor(body, out var support) ? GroundSurface.AcousticsAt(support.Shape as Node ?? support.Collider)
            : SurfaceAcoustics.Stone;
        return false;
    }

    internal static bool TryPlant(CharacterBody3D body, Vector3 sole, out FootContact contact) =>
        TryRay(body, sole, out contact) && IsFloor(body, contact.Normal);

    private static bool TryRay(CharacterBody3D body, Vector3 feet, out FootContact contact)
    {
        var up = body.UpDirection;
        var exclude = new Godot.Collections.Array<Rid> { body.GetRid() };
        using var ray = PhysicsRayQueryParameters3D.Create(feet + up * AboveSole, feet - up * BelowSole, body.CollisionMask, exclude);
        using var hit = body.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        contact = default;
        if (hit.Count == 0) return false;
        var surface = SurfaceHit.FromRay(hit);
        contact = new(surface.Collider, surface.Shape, hit["position"].AsVector3(), hit["normal"].AsVector3());
        return true;
    }

    internal static bool TryFloor(CharacterBody3D body, out FootContact floor)
    {
        floor = default;
        if (!body.IsOnFloor()) return false;
        float best = -1;
        for (int index = 0; index < body.GetSlideCollisionCount(); index++)
        {
            var slide = body.GetSlideCollision(index);
            for (int i = 0; i < slide.GetCollisionCount(); i++)
            {
                var normal = slide.GetNormal(i);
                float up = normal.Dot(body.UpDirection);
                if (up <= best || !IsFloor(body, normal)) continue;
                best = up;
                floor = new((Node)slide.GetCollider(i), slide.GetColliderShape(i), slide.GetPosition(i), normal);
            }
        }
        if (best >= 0) return true;
        // Floor snap can report a supporting floor without adding a slide collision.
        return TryRay(body, body.GlobalPosition, out floor) && IsFloor(body, floor.Normal)
            && Math.Abs((body.GlobalPosition - floor.Position).Dot(body.UpDirection)) <= SoleReach;
    }

    internal static bool IsFloor(CharacterBody3D body, Vector3 normal) =>
        normal.Dot(body.UpDirection) >= Mathf.Cos(body.FloorMaxAngle);
}
