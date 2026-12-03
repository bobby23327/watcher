using Godot;
using System;

internal static class KeeperRagdollRig
{
    private static readonly StringName BoneName = "bone_name";
    private static readonly StringName SwingSpan = "joint_constraints/swing_span";
    private static readonly StringName TwistSpan = "joint_constraints/twist_span";
    private readonly record struct Joint(float SwingDegrees, float TwistDegrees);

    internal static (PhysicalBone3D Pelvis, PhysicalBone3D Head) AddBones(Skeleton3D rig,
        PhysicalBoneSimulator3D simulation, uint worldMask)
    {
        var pelvis = Add(simulation, worldMask, "Pelvis", new BoxShape3D { Size = new(.33f, .25f, .26f) },
            new(Basis.Identity, new(0f, .035f, 0f)), 15f, null);
        Add(simulation, worldMask, "Chest", new BoxShape3D { Size = new(.35f, .39f, .26f) },
            new(Basis.Identity, new(0f, .198f, 0f)), 22f, new(28f, 18f));
        var head = Add(simulation, worldMask, "Head", new SphereShape3D { Radius = .115f },
            new(Basis.Identity, new(0f, .12f, -.037f)), 5f, new(38f, 30f));
        AddLimbs(rig, simulation, worldMask, "L");
        AddLimbs(rig, simulation, worldMask, "R");
        return (pelvis, head);
    }

    private static void AddLimbs(Skeleton3D rig, PhysicalBoneSimulator3D simulation, uint mask, string side)
    {
        AddLimb(rig, simulation, mask, "Arm" + side, "Forearm" + side, .069f, 2.4f, new(68f, 45f));
        AddLimb(rig, simulation, mask, "Forearm" + side, "Hand" + side, .054f, 1.7f, new(58f, 20f));
        AddLimb(rig, simulation, mask, "Thigh" + side, "Shin" + side, .085f, 6.5f, new(54f, 28f));
        AddLimb(rig, simulation, mask, "Shin" + side, "Boot" + side, .063f, 3.3f, new(61f, 12f));
        Add(simulation, mask, "Boot" + side, new BoxShape3D { Size = new(.126f, .148f, .256f) },
            new(Basis.Identity, new(0f, 0f, -.057f)), 1.1f, new(28f, 16f));
    }

    private static void AddLimb(Skeleton3D rig, PhysicalBoneSimulator3D simulation, uint mask,
        string name, string nextBone, float radius, float mass, Joint joint)
    {
        var rest = rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, name));
        var next = rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, nextBone));
        var segment = rest.AffineInverse() * next.Origin;
        var basis = new Basis(new Quaternion(Vector3.Up, segment.Normalized()));
        var shape = new CapsuleShape3D { Radius = radius, Height = segment.Length() + radius };
        Add(simulation, mask, name, shape, new(basis, segment * .5f), mass, joint);
    }

    private static PhysicalBone3D Add(PhysicalBoneSimulator3D simulation, uint mask, string name,
        Shape3D shape, Transform3D offset, float mass, Joint? joint)
    {
        var bone = new PhysicalBone3D
        {
            Name = name,
            BodyOffset = offset,
            // The bones react to world geometry and stay out of gameplay queries and mutual contacts.
            CollisionLayer = 0,
            CollisionMask = mask,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.On,
            Mass = mass,
            Friction = .75f,
            LinearDamp = .35f,
            AngularDamp = 3f,
        };
        bone.Set(BoneName, name);
        if (joint is { } limits) ConfigureJoint(bone, limits);
        using (shape) bone.AddChild(new CollisionShape3D { Shape = shape });
        simulation.AddChild(bone);
        if (bone.GetBoneId() < 0) throw new InvalidOperationException($"Ragdoll bone {name} is missing from the keeper rig.");
        return bone;
    }

    private static void ConfigureJoint(PhysicalBone3D bone, Joint limits)
    {
        bone.JointType = PhysicalBone3D.JointTypeEnum.Cone;
        // The cone's twist axis follows the long axis of the capsule.
        bone.JointRotation = new(0f, 0f, Mathf.Pi * .5f);
        bone.Set(SwingSpan, limits.SwingDegrees);
        bone.Set(TwistSpan, limits.TwistDegrees);
    }
}
