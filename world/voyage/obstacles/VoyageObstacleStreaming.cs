using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using VisualLayer = VoyageSceneSlot.Layer;

internal sealed partial class VoyageObstacleStreaming : Node3D
{
    private const float ProxyDistance = 3_000f;
    private const float ProxyRelease = 3_200f;
    private const float VisualPrefetch = 760f;
    private const float VisualDistance = 600f;
    private const float VisualRelease = 660f;
    private const float PrimedVisualRelease = VisualPrefetch + VisualRelease - VisualDistance;
    private const float CollisionDistance = 250f;
    private const float CollisionRelease = 330f;
    internal const float SafetyDistance = 72f;
    private const float DetailsDistance = 256f;
    private const float DetailsRelease = 300f;
    private const int ParallelVisualReads = 2;
    private const int DetachedCollisionCapacity = 4;
    private readonly HashSet<string> _assetDemand = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VoyageSceneCache.Read> _reads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PackedScene> _prepared = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _failed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reloadOnDemand = new(StringComparer.Ordinal);
    private readonly LinkedList<Slot> _detachedCollisions = new();
    private VoyageSceneRetirement _retiringCollision;
    private Slot[] _slots = [];
    private ulong _lastFrame = ulong.MaxValue;
    private Vector2 _origin;
    internal double PeakUpdateMillis { get; private set; }
    internal int PreparedVisualCount => _prepared.Count;

    internal (int Near, int Proxy, int Collisions) ResidentCounts
    {
        get
        {
            int near = 0, proxy = 0, collisions = 0;
            foreach (var slot in _slots)
            {
                if (slot.NearReady) ++near;
                if (slot.ProxyPresented) ++proxy;
                if (slot.Collision?.GetParent() != null) ++collisions;
            }
            return (near, proxy, collisions);
        }
    }

    internal readonly record struct Blockage(string Obstacle, string Failure)
    {
        internal bool Failed => Failure != null;
        internal string Reason => Failed ? $"外海障碍 {Obstacle} 资源加载失败" : $"正在准备外海障碍 {Obstacle}…";
    }

    private sealed class Slot(VoyageObstacle obstacle, Func<VoyageObstacle, VisualLayer, string> resolveScenePath)
    {
        internal VoyageObstacle Obstacle { get; } = obstacle;
        internal string NearPath { get; } = obstacle.IsMegastructure ? RequireScenePath(obstacle, VisualLayer.Near, resolveScenePath) : null;
        internal string ProxyPath { get; } = obstacle.IsMegastructure ? RequireScenePath(obstacle, VisualLayer.Proxy, resolveScenePath) : null;
        internal Node3D Anchor;
        internal Node3D Proxy;
        internal RegionalGraphicsWarmup ProxyWarmup;
        internal bool ProxyPresented;
        internal Node3D Visual;
        internal VoyageStructureVisualAssembly Assembly;
        internal VoyageSceneRetirement VisualRetirement;
        internal RegionalGraphicsWarmup Warmup;
        internal NearVisualPhase NearPhase;
        internal Node3D Collision;
        internal VoyageObstacleDetails Details;
        internal ulong ReadyPhysicsFrame = ulong.MaxValue;
        internal float CurrentDistance;
        internal float ApproachDistance;

        internal bool NearReady => NearPhase == NearVisualPhase.Presented;
        internal bool CanAdvanceNear => NearPhase switch
        {
            NearVisualPhase.Priming => CurrentDistance <= PrimedVisualRelease && (Warmup.CanAdvance || Warmup.IsComplete),
            NearVisualPhase.Primed => CurrentDistance <= VisualDistance,
            NearVisualPhase.Assembling or NearVisualPhase.Installed or NearVisualPhase.Prepared => CurrentDistance <= VisualRelease,
            NearVisualPhase.Warming => CurrentDistance <= VisualRelease && (Warmup.CanAdvance || Warmup.IsComplete),
            _ => false
        };
        internal bool Available(ulong physicsFrame) => physicsFrame >= ReadyPhysicsFrame && Collision.IsInsideTree();
        internal string Path(VisualLayer layer) => layer == VisualLayer.Near ? NearPath : ProxyPath;
    }

    private enum NearVisualPhase { Unloaded, Priming, Primed, Assembling, Installed, Warming, Prepared, Presented, Retiring }

    internal void Configure(VoyageObstacle[] obstacles, Func<VoyageObstacle, VisualLayer, string> resolveScenePath = null)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        resolveScenePath ??= static (obstacle, layer) => VoyageStructureKit.VisualScenePath(obstacle, layer == VisualLayer.Proxy);
        _slots = Array.ConvertAll(obstacles, obstacle => new Slot(obstacle, resolveScenePath));
    }

    private static string RequireScenePath(VoyageObstacle obstacle, VisualLayer layer,
        Func<VoyageObstacle, VisualLayer, string> resolveScenePath)
    {
        string path = resolveScenePath(obstacle, layer);
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException($"Obstacle {obstacle.Id} needs a {layer} scene path.");
        return path;
    }

    internal void SetOrigin(Vector2 origin)
    {
        if (!origin.IsFinite()) throw new ArgumentOutOfRangeException(nameof(origin));
        _origin = origin;
        foreach (var slot in _slots)
            if (slot.Anchor != null) MoveAnchor(slot);
    }

    internal void Tick(Vector2 focus, Vector2 forecast, bool horizon)
    {
        if (!focus.IsFinite()) throw new ArgumentOutOfRangeException(nameof(focus));
        if (!forecast.IsFinite()) throw new ArgumentOutOfRangeException(nameof(forecast));
        ulong frame = Engine.GetProcessFrames();
        if (_lastFrame == frame) return;
        _lastFrame = frame;
        long started = Stopwatch.GetTimestamp();
        RefreshDemand(focus, forecast);
        RefreshAssetDemand(horizon);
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

    internal bool CanEnter(Vector2 chartPoint) => !TryGetApproachBlockage(chartPoint, out _);
    internal bool RequiredReady(Vector2 chartPoint, bool requireVisual = true) =>
        !TryGetBlockage(chartPoint, CollisionDistance, requireVisual, out _);

    internal bool TryGetApproachBlockage(Vector2 chartPoint, out Blockage blockage) =>
        TryGetBlockage(chartPoint, SafetyDistance, requireVisual: true, out blockage);

    internal string BlockedReason(Vector2 chartPoint, bool requireVisual = true) =>
        TryGetBlockage(chartPoint, CollisionDistance, requireVisual, out var blockage) ? blockage.Reason : "";

    private bool TryGetBlockage(Vector2 chartPoint, float radius, bool requireVisual, out Blockage blockage)
    {
        if (!chartPoint.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartPoint));
        ulong physicsFrame = Engine.GetPhysicsFrames();
        blockage = default;
        foreach (var slot in _slots)
        {
            float distance = slot.Obstacle.DistanceTo(chartPoint);
            if (distance > radius) continue;
            bool needsNear = requireVisual && distance <= SafetyDistance && !slot.NearReady;
            if (!needsNear && slot.Available(physicsFrame)) continue;
            blockage = new(slot.Obstacle.Id, null);
            if (!needsNear || slot.NearPath == null || !_failed.TryGetValue(slot.NearPath, out string failure)) continue;
            blockage = new(slot.Obstacle.Id, failure);
            return true;
        }
        return blockage.Obstacle != null;
    }

    internal void Retry()
    {
        _reloadOnDemand.UnionWith(_failed.Keys);
        _failed.Clear();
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
        if (!TryClaimFrame()) return true;
        var obstacle = slot.Obstacle;
        if (slot.Collision == null)
            slot.Collision = obstacle.IsMegastructure ? VoyageStructureKit.CreateCollision(obstacle)
                : VoyageReefKit.CreateCollision(obstacle);
        else _detachedCollisions.Remove(slot);
        EnsureAnchor(slot).AddChild(slot.Collision);
        slot.ReadyPhysicsFrame = Engine.GetPhysicsFrames() + 1;
        return true;
    }

    private bool InstallVisual(bool horizon)
    {
        var near = Closest(static (_, s) => s.CanAdvanceNear)
            ?? Closest(static (stream, s) => s.Visual == null && s.CurrentDistance <= VisualDistance && stream.AssetReady(s, VisualLayer.Near));
        if (near != null)
        {
            if (!TryClaimFrame()) return true;
            if (WantsProxyReveal(near)) RevealProxy(near);
            else if (horizon && near.Obstacle.IsMegastructure && WantsProxy(near) && AssetReady(near, VisualLayer.Proxy)) StageProxy(near);
            else AdvanceNear(near);
            return true;
        }
        if (InstallFarVisual(horizon)) return true;
        if (!VoyageSurfacePreparation.Supported) return false;
        var priming = Closest(static (stream, s) => s.Obstacle.IsMegastructure && s.Visual == null &&
            s.CurrentDistance <= VisualPrefetch && stream.AssetReady(s, VisualLayer.Near));
        if (priming == null) return false;
        if (TryClaimFrame()) StageNear(priming);
        return true;
    }

    private bool InstallFarVisual(bool horizon)
    {
        var presenting = Closest(static (_, s) => WantsProxyReveal(s));
        if (presenting != null)
        {
            if (TryClaimFrame()) RevealProxy(presenting);
            return true;
        }
        if (!horizon) return false;
        var far = Closest(static (stream, s) => WantsProxy(s) && stream.AssetReady(s, VisualLayer.Proxy));
        if (far == null) return false;
        if (TryClaimFrame()) StageProxy(far);
        return true;
    }

    private void AdvanceNear(Slot slot)
    {
        switch (slot.NearPhase)
        {
            case NearVisualPhase.Unloaded: StageNear(slot); break;
            case NearVisualPhase.Priming: PrimeNear(slot); break;
            case NearVisualPhase.Primed:
            case NearVisualPhase.Assembling: AttachSector(slot); break;
            case NearVisualPhase.Installed: BeginWarmup(slot); break;
            case NearVisualPhase.Warming: StepWarmup(slot); break;
            case NearVisualPhase.Prepared: RevealNear(slot); break;
            default: throw new InvalidOperationException($"Obstacle {slot.Obstacle.Id} has no pending near visual work.");
        }
    }

    private void StageNear(Slot slot)
    {
        if (slot.Obstacle.IsMegastructure)
        {
            try
            {
                StageStructure(slot, _prepared[slot.NearPath]);
            }
            catch (InvalidDataException failure)
            {
                RememberFailure(slot.NearPath, failure.Message);
                return;
            }
        }
        else
        {
            slot.Visual = VoyageReefKit.CreateVisual(slot.Obstacle, false);
            slot.NearPhase = CompletedVisualPhase();
        }
        slot.Visual.Hide();
        EnsureAnchor(slot).AddChild(slot.Visual);
    }

    private void StageStructure(Slot slot, PackedScene scene)
    {
        var assembly = new VoyageStructureVisualAssembly(scene);
        try
        {
            if (VoyageSurfacePreparation.Supported) slot.Warmup = RegionalGraphicsWarmup.CreateStructure(this, scene);
        }
        catch (InvalidDataException)
        {
            assembly.Root.Free();
            throw;
        }
        slot.Assembly = assembly;
        slot.Visual = assembly.Root;
        slot.NearPhase = slot.Warmup == null ? NearVisualPhase.Assembling : NearVisualPhase.Priming;
    }

    private static void PrimeNear(Slot slot)
    {
        if (slot.Warmup.CanAdvance) slot.Warmup.Advance();
        if (slot.Warmup.IsComplete) slot.NearPhase = NearVisualPhase.Primed;
    }

    private static void AttachSector(Slot slot)
    {
        slot.NearPhase = NearVisualPhase.Assembling;
        if (!slot.Assembly.AttachNext()) return;
        slot.Assembly = null;
        slot.NearPhase = slot.Warmup?.IsComplete == true ? NearVisualPhase.Prepared : CompletedVisualPhase();
    }

    private static NearVisualPhase CompletedVisualPhase() => RegionalGraphicsWarmup.Supported
        ? NearVisualPhase.Installed : NearVisualPhase.Prepared;

    private void BeginWarmup(Slot slot)
    {
        slot.Warmup = RegionalGraphicsWarmup.Create(this, slot.Visual);
        FinishWarmupIfReady(slot);
    }

    private static void StepWarmup(Slot slot)
    {
        if (slot.Warmup.CanAdvance) slot.Warmup.Advance();
        FinishWarmupIfReady(slot);
    }

    private static void FinishWarmupIfReady(Slot slot)
    {
        if (!slot.Warmup.IsComplete)
        {
            slot.NearPhase = NearVisualPhase.Warming;
            return;
        }
        slot.Warmup.Dispose();
        slot.Warmup = null;
        slot.NearPhase = NearVisualPhase.Prepared;
    }

    private static void RevealNear(Slot slot)
    {
        slot.NearPhase = NearVisualPhase.Presented;
        slot.Visual.Show();
        slot.Proxy?.Hide();
        slot.Warmup?.Dispose();
        slot.Warmup = null;
    }

    private void StageProxy(Slot slot)
    {
        if (slot.Obstacle.IsMegastructure && VoyageSurfacePreparation.Supported && !PrepareProxy(slot)) return;
        var root = slot.Obstacle.IsMegastructure ? _prepared[slot.ProxyPath].Instantiate()
            : VoyageReefKit.CreateVisual(slot.Obstacle, true);
        if (root is not Node3D proxy)
        {
            root?.Free();
            ReleaseProxyWarmup(slot);
            RememberFailure(slot.ProxyPath, "scene root must be Node3D");
            return;
        }
        proxy.Hide();
        EnsureAnchor(slot).AddChild(proxy);
        slot.Proxy = proxy;
    }

    private bool PrepareProxy(Slot slot)
    {
        if (slot.ProxyWarmup == null)
        {
            try { slot.ProxyWarmup = RegionalGraphicsWarmup.CreateStructure(this, _prepared[slot.ProxyPath]); }
            catch (InvalidDataException failure) { RememberFailure(slot.ProxyPath, failure.Message); }
        }
        else if (slot.ProxyWarmup.CanAdvance) slot.ProxyWarmup.Advance();
        return slot.ProxyWarmup?.IsComplete == true;
    }

    private static void RevealProxy(Slot slot)
    {
        slot.Proxy.Show();
        slot.ProxyPresented = true;
        ReleaseProxyWarmup(slot);
        if (!slot.NearReady) return;
        slot.Visual.Hide();
        slot.NearPhase = NearVisualPhase.Prepared;
    }

    private static bool WantsProxyReveal(Slot slot) => slot.Proxy != null && !slot.Proxy.Visible &&
        slot.CurrentDistance <= ProxyRelease && (!slot.NearReady || slot.CurrentDistance > VisualRelease);

    private static bool WantsProxy(Slot slot) => slot.Proxy == null && slot.CurrentDistance <= ProxyDistance
        && (!slot.NearReady || slot.CurrentDistance > VisualRelease);

    private void RefreshAssetDemand(bool horizon)
    {
        _assetDemand.Clear();
        foreach (var slot in _slots)
        {
            if (!slot.Obstacle.IsMegastructure) continue;
            if (slot.Visual == null && slot.ApproachDistance <= VisualPrefetch) _assetDemand.Add(slot.NearPath);
            if (horizon && WantsProxy(slot)) _assetDemand.Add(slot.ProxyPath);
        }
        foreach (string path in _prepared.Keys)
            if (!_assetDemand.Contains(path)) _prepared.Remove(path);
    }

    private void PrefetchVisuals(bool horizon)
    {
        if (_reads.Count >= ParallelVisualReads) return;
        var near = Closest(static (stream, s) => stream.NeedsRead(s.NearPath));
        if (near != null) StartRead(near.NearPath);
        if (_reads.Count >= ParallelVisualReads || !horizon) return;
        var far = Closest(static (stream, s) => stream.NeedsRead(s.ProxyPath));
        if (far != null) StartRead(far.ProxyPath);
    }

    private bool NeedsRead(string path) => path != null && _assetDemand.Contains(path) &&
        !_reads.ContainsKey(path) && !_prepared.ContainsKey(path) && !_failed.ContainsKey(path);

    private void StartRead(string path)
    {
        // A failed assembly can leave a PackedScene alive in the engine cache.
        var cache = _reloadOnDemand.Contains(path) ? ResourceLoader.CacheMode.Replace : ResourceLoader.CacheMode.Reuse;
        _reads.Add(path, VoyageSceneCache.Read.Acquire(path, cache));
    }

    private bool AssetReady(Slot slot, VisualLayer layer) =>
        !slot.Obstacle.IsMegastructure || _prepared.ContainsKey(slot.Path(layer));

    private void PollRead()
    {
        foreach (var (path, read) in _reads)
        {
            read.Poll();
            if (!read.Finished) continue;
            _reads.Remove(path);
            read.Release();
            if (read.Failure != null) RememberFailure(path, read.Failure);
            else
            {
                _reloadOnDemand.Remove(path);
                if (_assetDemand.Contains(path)) _prepared.Add(path, read.Scene);
            }
            return;
        }
    }

    private void RememberFailure(string path, string reason)
    {
        _prepared.Remove(path);
        string failure = $"{path} ({reason})";
        _failed.Add(path, failure);
        GD.PushWarning($"Cannot stream obstacle scene {failure}.");
    }

    private bool InstallDetails()
    {
        var slot = Closest(static (_, s) => s.NearReady && s.Details == null && s.CurrentDistance <= DetailsDistance);
        if (slot == null) return false;
        if (!TryClaimFrame()) return true;
        slot.Details = VoyageObstacleDetails.Create(slot.Obstacle);
        EnsureAnchor(slot).AddChild(slot.Details);
        return true;
    }

    private void ReleaseDistant(bool horizon)
    {
        if (_retiringCollision != null)
        {
            if (TryClaimFrame() && _retiringCollision.Advance()) _retiringCollision = null;
            return;
        }
        foreach (var slot in _slots)
        {
            if (slot.Details != null && slot.CurrentDistance > DetailsRelease)
            {
                if (!TryClaimFrame()) return;
                slot.Details.QueueFree();
                slot.Details = null;
                return;
            }
            if (slot.Collision?.GetParent() != null && slot.ApproachDistance > CollisionRelease)
            {
                if (!TryClaimFrame()) return;
                DetachCollision(slot);
                return;
            }
            if (TryReleaseVisual(slot, horizon)) return;
        }
    }

    private void DetachCollision(Slot slot)
    {
        slot.Anchor.RemoveChild(slot.Collision);
        slot.ReadyPhysicsFrame = ulong.MaxValue;
        _detachedCollisions.AddLast(slot);
        if (_detachedCollisions.Count <= DetachedCollisionCapacity) return;
        var oldest = _detachedCollisions.First.Value;
        _detachedCollisions.RemoveFirst();
        _retiringCollision = new(oldest.Collision);
        oldest.Collision = null;
    }

    private bool TryReleaseVisual(Slot slot, bool horizon)
    {
        if (slot.VisualRetirement != null)
        {
            if (TryClaimFrame() && slot.VisualRetirement.Advance()) ClearNear(slot);
            return true;
        }
        float nearRelease = slot.NearPhase is NearVisualPhase.Priming or NearVisualPhase.Primed
            ? PrimedVisualRelease : VisualRelease;
        if (slot.Visual != null && slot.CurrentDistance > nearRelease)
        {
            if (slot.NearReady && horizon && slot.CurrentDistance <= ProxyDistance) return false;
            if (!TryClaimFrame()) return true;
            BeginNearRetirement(slot);
            return true;
        }
        if (slot.Proxy == null)
        {
            if (slot.ProxyWarmup == null || (horizon && WantsProxy(slot))) return false;
            if (TryClaimFrame()) ReleaseProxyWarmup(slot);
            return true;
        }
        if (slot.CurrentDistance <= ProxyRelease) return false;
        if (!TryClaimFrame()) return true;
        ReleaseProxyWarmup(slot);
        slot.Proxy.QueueFree();
        slot.Proxy = null;
        slot.ProxyPresented = false;
        return true;
    }

    private static void ReleaseProxyWarmup(Slot slot)
    {
        slot.ProxyWarmup?.Dispose();
        slot.ProxyWarmup = null;
    }

    private static void BeginNearRetirement(Slot slot)
    {
        slot.Assembly = null;
        slot.Warmup?.Dispose();
        slot.Warmup = null;
        slot.Visual.Hide();
        slot.VisualRetirement = new(slot.Visual);
        slot.NearPhase = NearVisualPhase.Retiring;
    }

    private static void ReleaseNear(Slot slot)
    {
        slot.Warmup?.Dispose();
        slot.Visual.QueueFree();
        ClearNear(slot);
    }

    private static void ClearNear(Slot slot)
    {
        slot.Assembly = null;
        slot.Warmup = null;
        slot.VisualRetirement = null;
        slot.Visual = null;
        slot.NearPhase = NearVisualPhase.Unloaded;
    }

    private bool TryClaimFrame() => RegionalStreamFrameBudget.TryClaim(this, RegionalStreamLane.VoyageObstacle);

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

    public override void _EnterTree()
    {
        _lastFrame = ulong.MaxValue;
        foreach (var slot in _slots)
            if (slot.Collision?.GetParent() != null) slot.ReadyPhysicsFrame = Engine.GetPhysicsFrames() + 1;
    }

    public override void _Ready()
    {
        if (!VoyageSurfacePreparation.Supported) return;
        for (Node parent = GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent is not Main patrol || !patrol.OpeningComplete) continue;
            Callable.From(() => VoyageSurfacePreparation.StartUncoveredPatrol(patrol)).CallDeferred();
            return;
        }
    }

    public override void _ExitTree()
    {
        var tree = GetTree();
        foreach (var read in _reads.Values) read.Release(tree);
        _reads.Clear();
        _prepared.Clear();
        _retiringCollision?.FreeRemaining();
        _retiringCollision = null;
        foreach (var slot in _detachedCollisions)
        {
            slot.Collision.Free();
            slot.Collision = null;
        }
        _detachedCollisions.Clear();
        foreach (var slot in _slots)
        {
            ReleaseProxyWarmup(slot);
            if (slot.Visual != null && !slot.NearReady) ReleaseNear(slot);
        }
    }
}
