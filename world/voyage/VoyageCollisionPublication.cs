using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageCollisionPublication : IDisposable
{
    private readonly SceneTree _tree;
    private readonly Node3D[] _roots;
    private readonly HashSet<CollisionObject3D> _active = [];

    internal VoyageCollisionPublication(SceneTree tree, params Node3D[] roots)
    {
        _tree = tree;
        _roots = roots;
        foreach (var root in roots)
        {
            if (root is CollisionObject3D body) _active.Add(body);
            using var children = (Godot.Collections.Array)root.FindChildren("*", nameof(CollisionObject3D), owned: false);
            foreach (var child in children) _active.Add((CollisionObject3D)child.AsGodotObject());
        }
        tree.NodeAdded += Register;
        tree.NodeRemoved += Unregister;
    }

    private void Register(Node node)
    {
        if (node is not CollisionObject3D body) return;
        foreach (var root in _roots)
        {
            if (root != body && !root.IsAncestorOf(body)) continue;
            _active.Add(body);
            return;
        }
    }

    private void Unregister(Node node)
    {
        if (node is CollisionObject3D body) _active.Remove(body);
    }

    internal void Flush()
    {
        foreach (var collider in _active)
        {
            collider.ForceUpdateTransform();
            if (collider is PhysicsBody3D body) FlushKinematic(body);
        }
    }

    private static void FlushKinematic(PhysicsBody3D body)
    {
        var rid = body.GetRid();
        if (PhysicsServer3D.BodyGetMode(rid) != PhysicsServer3D.BodyMode.Kinematic || !HasEnabledShape(body)) return;
        var space = PhysicsServer3D.BodyGetSpace(rid);
        if (!space.IsValid) return;
        var pose = body.GlobalTransform;
        if (PhysicsServer3D.BodyGetState(rid, PhysicsServer3D.BodyState.Transform).AsTransform3D().Origin == pose.Origin) return;

        // Jolt queues an in-space kinematic transform for the next step. Reinsertion applies the new
        // broadphase position immediately and keeps the body RID, creation velocities and node interpolation history.
        PhysicsServer3D.BodySetSpace(rid, default);
        PhysicsServer3D.BodySetState(rid, PhysicsServer3D.BodyState.Transform, pose);
        PhysicsServer3D.BodySetSpace(rid, space);
    }

    private static bool HasEnabledShape(CollisionObject3D body)
    {
        foreach (int id in body.GetShapeOwners())
        {
            uint owner = (uint)id;
            if (!body.IsShapeOwnerDisabled(owner) && body.ShapeOwnerGetShapeCount(owner) != 0) return true;
        }
        return false;
    }

    public void Dispose()
    {
        _tree.NodeAdded -= Register;
        _tree.NodeRemoved -= Unregister;
        _active.Clear();
    }
}
