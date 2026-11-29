using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

internal sealed partial class VoyageObstacleStreaming : Node3D
{
    private const float ProxyDistance = 3_000f;
    private const float ProxyRelease = 3_200f;
    private const float VisualPrefetch = 760f;
    private const float VisualDistance = 600f;
    private const float VisualRelease = 660f;
    private const float CollisionDistance = 250f;
    private const float CollisionRelease = 330f;
    private const float SafetyDistance = 72f;
    private const float DetailsDistance = 256f;
    private const float DetailsRelease = 300f;
    private readonly HashSet<string> _reads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PackedScene> _prepared = new(StringComparer.Ordinal);
    private Slot[] _slots = [];
    private ulong _lastFrame = ulong.MaxValue;
    private Vector2 _origin;
    internal double PeakUpdateMillis { get; private set; }

    internal (int Near, int Proxy, int Collisions) ResidentCounts
    {
        get
        {
            int near = 0, proxy = 0, collisions = 0;
            foreach (var slot in _slots)
            {
                if (slot.Visual != null) ++near;
                if (slot.Proxy != null) ++proxy;
                if (slot.Collision?.GetParent() != null) ++collisions;
            }
            return (near, proxy, collisions);
        }
    }

    private sealed class Slot(VoyageObstacle obstacle)
    {
        internal VoyageObstacle Obstacle { get; } = obstacle;
        internal Node3D Anchor;
        internal Node3D Proxy;
        internal Node3D Visual;
        internal Node3D Collision;
        internal VoyageObstacleDetails Details;
        internal ulong ReadyPhysicsFrame = ulong.MaxValue;
        internal float CurrentDistance;
        internal float ApproachDistance;

        internal bool Available(ulong physicsFrame) => physicsFrame >= ReadyPhysicsFrame;
    }

    internal void Configure(VoyageObstacle[] obstacles)
    {
        _slots = Array.ConvertAll(obstacles, static obstacle => new Slot(obstacle));
    }

    internal void SetOrigin(Vector2 origin)
    {
        _origin = origin;
        foreach (var slot in _slots)
            if (slot.Anchor != null) MoveAnchor(slot);
    }

    internal void Tick(Vector2 focus, Vector2 forecast, bool horizon)
    {
        ulong frame = Engine.GetProcessFrames();
        if (_lastFrame == frame) return;
        _lastFrame = frame;
        long started = Stopwatch.GetTimestamp();
        RefreshDemand(focus, forecast);
        PollRead();
        PrefetchVisuals(horizon);
        if (!InstallCollision() && !InstallVisual(horizon) && !InstallDetails()) ReleaseDistant(horizon);
        PeakUpdateMillis = Math.Max(PeakUpdateMillis, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private void RefreshDemand(Vector2 focus, Vector2 forecast)
    {
        foreach (var slot in _slots)
        {
            slot.CurrentDistance = slot.Obstacle.DistanceTo(focus);
            slot.ApproachDistance = Mathf.Min(slot.CurrentDistance, slot.Obstacle.DistanceTo(forecast));
        }
    }

    internal bool CanEnter(Vector2 chartPoint) => ReadyWithin(chartPoint, SafetyDistance, true);
    internal bool RequiredReady(Vector2 chartPoint, bool requireVisual = true) =>
        ReadyWithin(chartPoint, CollisionDistance, requireVisual);

    private bool ReadyWithin(Vector2 chartPoint, float radius, bool requireVisual)
    {
        ulong physicsFrame = Engine.GetPhysicsFrames();
        foreach (var slot in _slots)
        {
            float distance = slot.Obstacle.DistanceTo(chartPoint);
            if (distance <= radius && (!slot.Available(physicsFrame) || (requireVisual && distance <= SafetyDistance && slot.Visual == null)))
                return false;
        }
        return true;
    }

    internal bool HasPhysicalObstacle(Vector2 chartPoint)
    {
        ulong physicsFrame = Engine.GetPhysicsFrames();
        foreach (var slot in _slots)
            if (slot.Available(physicsFrame) && slot.Obstacle.DistanceTo(chartPoint) <= SafetyDistance) return true;
        return false;
    }

    internal void PresentDetails(float tide, float seconds, Camera3D camera)
    {
        foreach (var slot in _slots) slot.Details?.Present(tide, seconds, camera);
    }

    private bool InstallCollision()
    {
        var slot = Closest(static (_, s) => s.ApproachDistance <= CollisionDistance &&
            (s.Collision == null || s.Collision.GetParent() == null));
        if (slot == null) return false;
        var obstacle = slot.Obstacle;
        slot.Collision ??= obstacle.IsMegastructure ? VoyageStructureKit.CreateCollision(obstacle)
            : VoyageReefKit.CreateCollision(obstacle);
        EnsureAnchor(slot).AddChild(slot.Collision);
        slot.ReadyPhysicsFrame = Engine.GetPhysicsFrames() + 1;
        return true;
    }

    private bool InstallVisual(bool horizon)
    {
        var near = Closest(static (stream, s) => s.Visual == null && s.CurrentDistance <= VisualDistance && stream.AssetReady(s, false));
        if (near != null)
        {
            near.Visual = CreateVisual(near, false);
            if (near.Proxy != null) near.Proxy.Hide();
            return true;
        }
        if (!horizon) return false;
        var far = Closest(static (stream, s) => s.Proxy == null && s.Visual == null && s.CurrentDistance <= ProxyDistance && stream.AssetReady(s, true));
        if (far == null) return false;
        far.Proxy = CreateVisual(far, true);
        return true;
    }

    private Node3D CreateVisual(Slot slot, bool proxy)
    {
        var obstacle = slot.Obstacle;
        Node3D visual = obstacle.IsMegastructure ? VoyageStructureKit.CreateVisual(obstacle, proxy)
            : VoyageReefKit.CreateVisual(obstacle, proxy);
        EnsureAnchor(slot).AddChild(visual);
        return visual;
    }

    private void PrefetchVisuals(bool horizon)
    {
        if (_reads.Count >= 2) return;
        var near = Closest(static (stream, s) => s.Obstacle.IsMegastructure && s.Visual == null &&
            s.ApproachDistance <= VisualPrefetch && stream.NeedsRead(s, false));
        if (near != null) StartRead(near, false);
        if (_reads.Count >= 2 || !horizon) return;
        var far = Closest(static (stream, s) => s.Obstacle.IsMegastructure && s.Proxy == null &&
            s.CurrentDistance <= ProxyDistance && stream.NeedsRead(s, true));
        if (far != null) StartRead(far, true);
    }

    private bool NeedsRead(Slot slot, bool proxy)
    {
        string path = VoyageStructureKit.VisualScenePath(slot.Obstacle, proxy);
        return !_reads.Contains(path) && !_prepared.ContainsKey(path);
    }

    private void StartRead(Slot slot, bool proxy)
    {
        string path = VoyageStructureKit.VisualScenePath(slot.Obstacle, proxy);
        var error = ResourceLoader.LoadThreadedRequest(path, nameof(PackedScene));
        if (error != Error.Ok)
            throw new IOException($"Cannot request obstacle {slot.Obstacle.Id} at {path}: {error}.");
        _reads.Add(path);
    }

    private bool AssetReady(Slot slot, bool proxy)
    {
        if (!slot.Obstacle.IsMegastructure) return true;
        return _prepared.ContainsKey(VoyageStructureKit.VisualScenePath(slot.Obstacle, proxy));
    }

    private void PollRead()
    {
        foreach (string path in _reads)
        {
            var status = ResourceLoader.LoadThreadedGetStatus(path);
            if (status == ResourceLoader.ThreadLoadStatus.InProgress) continue;
            if (status != ResourceLoader.ThreadLoadStatus.Loaded || ResourceLoader.LoadThreadedGet(path) is not PackedScene scene)
                throw new IOException($"Cannot load obstacle scene {path}: {status}.");
            _prepared.Add(path, scene);
            _reads.Remove(path);
            return;
        }
    }

    private bool InstallDetails()
    {
        var slot = Closest(static (_, s) => s.Visual != null && s.Details == null && s.CurrentDistance <= DetailsDistance);
        if (slot == null) return false;
        slot.Details = VoyageObstacleDetails.Create(slot.Obstacle);
        EnsureAnchor(slot).AddChild(slot.Details);
        return true;
    }

    private void ReleaseDistant(bool horizon)
    {
        foreach (var slot in _slots)
        {
            if (slot.Details != null && slot.CurrentDistance > DetailsRelease)
            {
                slot.Details.QueueFree();
                slot.Details = null;
                return;
            }
            if (slot.Collision?.GetParent() != null && slot.ApproachDistance > CollisionRelease)
            {
                slot.Anchor.RemoveChild(slot.Collision);
                slot.ReadyPhysicsFrame = ulong.MaxValue;
                return;
            }
            if (TryReleaseVisual(slot, horizon)) return;
        }
    }

    private bool TryReleaseVisual(Slot slot, bool horizon)
    {
        if (slot.Visual != null && slot.CurrentDistance > VisualRelease)
        {
            if (horizon && slot.CurrentDistance <= ProxyDistance && !EnsureProxy(slot)) return false;
            slot.Visual.Hide();
            slot.Visual.QueueFree();
            slot.Visual = null;
            slot.Proxy?.Show();
            return true;
        }
        if (slot.Proxy == null || slot.CurrentDistance <= ProxyRelease) return false;
        slot.Proxy.QueueFree();
        slot.Proxy = null;
        return true;
    }

    private bool EnsureProxy(Slot slot)
    {
        if (slot.Proxy != null) return true;
        if (!AssetReady(slot, true)) return false;
        slot.Proxy = CreateVisual(slot, true);
        return true;
    }

    private Node3D EnsureAnchor(Slot slot)
    {
        if (slot.Anchor != null) return slot.Anchor;
        slot.Anchor = new Node3D { Name = slot.Obstacle.Id, Rotation = Vector3.Up * slot.Obstacle.Yaw };
        MoveAnchor(slot);
        AddChild(slot.Anchor);
        return slot.Anchor;
    }

    private void MoveAnchor(Slot slot)
    {
        Vector2 offset = slot.Obstacle.Center - _origin;
        slot.Anchor.Position = new Vector3(offset.X, 0f, offset.Y);
        if (slot.Anchor.IsInsideTree()) slot.Anchor.ResetPhysicsInterpolation();
    }

    private Slot Closest(Func<VoyageObstacleStreaming, Slot, bool> accept)
    {
        Slot nearest = null;
        foreach (var slot in _slots)
            if ((nearest == null || slot.ApproachDistance < nearest.ApproachDistance) && accept(this, slot)) nearest = slot;
        return nearest;
    }

    public override void _ExitTree()
    {
        foreach (var slot in _slots)
            if (slot.Collision != null && slot.Collision.GetParent() == null) slot.Collision.Free();
    }
}
