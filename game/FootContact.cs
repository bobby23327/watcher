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
    internal static readonly Variant PositionKey = "position", NormalKey = "normal";
    private static readonly Variant ColliderKey = "collider", ShapeKey = "shape";

    internal static bool TrySample(SurveyWalker body, bool left, out FootContact contact, out SurfaceAcoustics ground)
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

    internal static bool TryPlant(SurveyWalker body, Vector3 sole, out FootContact contact) =>
        TryRay(body, sole, out contact) && IsFloor(body, contact.Normal);

    private static bool TryRay(SurveyWalker body, Vector3 feet, out FootContact contact)
    {
        var up = body.UpDirection;
        using var hit = body.TraceFootRay(feet + up * AboveSole, feet - up * BelowSole);
        contact = default;
        if (hit.Count == 0) return false;
        var surface = SurfaceHit.FromCollider(hit[ColliderKey].As<Node>(), hit[ShapeKey].AsInt32());
        contact = new(surface.Collider, surface.Shape, hit[PositionKey].AsVector3(), hit[NormalKey].AsVector3());
        return true;
    }

    internal static bool TryFloor(SurveyWalker body, out FootContact floor)
    {
        floor = default;
        if (!body.IsOnFloor()) return false;
        var up = body.UpDirection;
        float floorDot = Mathf.Cos(body.FloorMaxAngle);
        float best = -1;
        for (int index = 0, slides = body.GetSlideCollisionCount(); index < slides; index++)
        {
            var slide = body.GetSlideCollision(index);
            for (int i = 0, count = slide.GetCollisionCount(); i < count; i++)
            {
                var normal = slide.GetNormal(i);
                float alignment = normal.Dot(up);
                if (alignment > best && alignment >= floorDot)
                {
                    best = alignment;
                    floor = new((Node)slide.GetCollider(i), slide.GetColliderShape(i), slide.GetPosition(i), normal);
                }
            }
        }
        return best >= 0 || TrySnappedFloor(body, out floor);
    }

    internal static bool TrySnappedFloor(SurveyWalker body, out FootContact floor)
    {
        // Floor snap can report a supporting floor without adding a slide collision.
        var feet = body.GlobalPosition;
        return TryRay(body, feet, out floor) && IsFloor(body, floor.Normal)
            && Math.Abs((feet - floor.Position).Dot(body.UpDirection)) <= SoleReach;
    }

    internal static bool IsFloor(CharacterBody3D body, Vector3 normal) =>
        normal.Dot(body.UpDirection) >= Mathf.Cos(body.FloorMaxAngle);
}
