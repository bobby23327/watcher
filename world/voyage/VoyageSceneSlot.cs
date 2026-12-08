using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

internal sealed class VoyageSceneSlot
{
    public enum Phase { Unloaded, Reading, Prepared, Staged, Installing, AwaitingGraphics, Warming, Installed, Retiring, Failed }
    public enum Layer { Near, Proxy }
    public enum GraphicsPreparation { Immediate, Warmup }

    private static readonly bool TraceRetirement = Array.IndexOf(OS.GetCmdlineUserArgs(), "trace-coast-retirement") >= 0;

    private readonly string _path;
    private readonly IslandVisualTier _visualTier;
    private VoyageSceneCache.Read _read;
    private PackedScene _packed;
    private Node3D _scene;
    private VoyageSceneAssembly _assembly;
    private VoyageSceneRetirement _retirement;
    private RegionalGraphicsWarmup _warmup;
    private Task _collisionPreparation;
    private GraphicsPreparation _graphicsPreparation;
    private ulong _installedAt;
    private bool _publishedVisibility;
    public Phase State { get; private set; }
    internal string ResourcePath => _path;
    public Layer Detail { get; }
    public string Failure { get; private set; } = "";
    public bool Available => State == Phase.Installed && CollisionAvailable;
    public bool CollisionAvailable => (State is Phase.AwaitingGraphics or Phase.Warming or Phase.Installed) &&
        _scene.IsInsideTree() && Engine.GetPhysicsFrames() > _installedAt;
    public bool HasScene => State is Phase.Staged or Phase.Installing or Phase.AwaitingGraphics or Phase.Warming or Phase.Installed or Phase.Retiring;
    public bool HasAsset => State == Phase.Prepared || HasScene;
    public bool CanInstall => State is Phase.Prepared or Phase.Staged or Phase.Installing or Phase.AwaitingGraphics ||
        State == Phase.Warming && (_warmup.CanAdvance || _warmup.IsComplete);
    internal bool PreparingCollision => _collisionPreparation is { IsCompleted: false };
    public bool Presented => State == Phase.Installed && _publishedVisibility;
    public bool WantsRead { get; set; }
    public bool WantsEntry { get; set; }
    public float Priority { get; set; }
    public bool Show { get; set; } = true;
    public Vector2 Center { get; }
    internal IslandHlodProxy HlodProxy { get; private set; }
    internal static int PendingReadDrains => VoyageSceneCache.Read.Draining;
    internal static bool UsesDummyMeshes { get; } = DisplayServer.GetName() == "headless" ||
        RenderingServer.GetRenderingDevice() == null;

    internal static Resource ReadWithoutRenderingDevice(string path, ResourceLoader.CacheMode cacheMode) =>
        // Dummy mesh RID storage cannot safely allocate on a loader thread while the main thread assembles scenes.
        ResourceLoader.Load(path, nameof(PackedScene), cacheMode);

    public VoyageSceneSlot(string path, Vector2 center, Layer detail, IslandVisualTier visualTier = IslandVisualTier.None)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("A voyage scene slot needs a resource path.");
        _path = path;
        _visualTier = visualTier;
        Center = center;
        Detail = detail;
    }

    public void Request(ResourceLoader.CacheMode cacheMode = ResourceLoader.CacheMode.Reuse)
    {
        RequireState(Phase.Unloaded);
        _read = VoyageSceneCache.Read.Acquire(_path, cacheMode);
        State = Phase.Reading;
        CollectRead();
    }

    public void Poll()
    {
        RequireState(Phase.Reading);
        _read.Poll();
        CollectRead();
    }

    private void CollectRead()
    {
        if (!_read.Finished) return;
        var failure = _read.Failure;
        _packed = _read.Scene;
        _read.Release();
        _read = null;
        if (failure == null) State = Phase.Prepared;
        else Fail(failure);
    }

    public void Reuse(PackedScene packed)
    {
        RequireState(Phase.Unloaded);
        ArgumentNullException.ThrowIfNull(packed);
        _packed = packed;
        State = Phase.Prepared;
    }

    public void Stage(Vector2 origin, GraphicsPreparation graphicsPreparation = GraphicsPreparation.Immediate,
        SceneTree collisionPreparationTree = null)
    {
        RequireState(Phase.Prepared);
        var node = _packed.Instantiate();
        if (node is not Node3D scene)
        {
            node.Free();
            Fail("scene root must be Node3D");
            return;
        }
        if (Detail == Layer.Proxy) DisableProxyShadows(scene);
        _scene = scene;
        _graphicsPreparation = graphicsPreparation;
        State = Phase.Staged;
        Rebase(origin);
        try
        {
            if (_visualTier != IslandVisualTier.None) HlodProxy = new(scene, _visualTier);
            var collisionShapes = collisionPreparationTree != null && (scene is LegacyWatchCoast or LegacyWatchProps)
                ? VoyageCollisionPreparation.FindShapes(scene) : [];
            if (scene is IVoyageBatchedScene batched) _assembly = batched.BeginAssembly();
            if (collisionShapes.Length != 0)
                _collisionPreparation = VoyageCollisionPreparation.Start(collisionPreparationTree, collisionShapes);
        }
        catch (InvalidDataException failure)
        {
            DiscardScene();
            Fail(failure.Message);
        }
    }

    private static void DisableProxyShadows(Node node)
    {
        if (node is GeometryInstance3D geometry)
            geometry.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++) DisableProxyShadows(node.GetChild(i));
    }

    public void InstallStep(Node3D parent)
    {
        if (PreparingCollision) return;
        _collisionPreparation?.GetAwaiter().GetResult();
        _collisionPreparation = null;
        if (State is Phase.AwaitingGraphics or Phase.Warming)
        {
            PrepareGraphics(parent);
            return;
        }
        if (!MountNext(parent)) return;
        _installedAt = Engine.GetPhysicsFrames();
        State = _graphicsPreparation == GraphicsPreparation.Warmup ? Phase.AwaitingGraphics : Phase.Installed;
    }

    private bool MountNext(Node3D parent)
    {
        if (State == Phase.Staged)
        {
            _scene.Hide();
            parent.AddChild(_scene);
            State = Phase.Installing;
            return _assembly == null;
        }
        RequireState(Phase.Installing);
        return _assembly.AttachNext();
    }

    private void PrepareGraphics(Node3D parent)
    {
        if (State == Phase.AwaitingGraphics) _warmup = RegionalGraphicsWarmup.Create(parent, _scene);
        else if (_warmup.CanAdvance) _warmup.Advance();
        if (!_warmup.IsComplete)
        {
            State = Phase.Warming;
            return;
        }
        _warmup.Dispose();
        _warmup = null;
        State = Phase.Installed;
    }

    public void Rebase(Vector2 origin)
    {
        if (_scene is null) return;
        var offset = Center - origin;
        _scene.Position = new(offset.X, 0f, offset.Y);
        if (_scene.IsInsideTree() && State != Phase.Retiring) _scene.ResetPhysicsInterpolation();
    }

    public void ApplyVisibility()
    {
        if (State == Phase.Installed && _publishedVisibility != Show)
            _scene.Visible = _publishedVisibility = Show;
    }

    public bool NeedsReveal(bool show) => show && State == Phase.Installed && !_publishedVisibility;

    internal bool RetireStep()
    {
        if (PreparingCollision) return false;
        if (!TraceRetirement) return RetireSceneBatch();
        long started = Stopwatch.GetTimestamp();
        bool finished = RetireSceneBatch();
        LogRetirement(started, started, Stopwatch.GetTimestamp());
        return finished;
    }

    private bool RetireSceneBatch()
    {
        if (State != Phase.Retiring)
        {
            _scene.Hide();
            _scene.SetProcess(false);
            _scene.SetPhysicsProcess(false);
            _warmup?.Dispose();
            _warmup = null;
            _assembly?.BeginRetirement();
            State = Phase.Retiring;
            return false;
        }
        if (_assembly != null)
        {
            if (!_assembly.RetireNext()) return false;
            _assembly = null;
        }
        _retirement ??= new(_scene);
        if (!_retirement.Advance()) return false;
        ClearScene();
        return true;
    }

    public void Deactivate()
    {
        if (!HasScene) throw new InvalidOperationException($"The voyage scene {_path} is {State} and has no root to remove.");
        long started = TraceRetirement ? Stopwatch.GetTimestamp() : 0;
        var parent = _scene.GetParent();
        if (parent != null) parent.RemoveChild(_scene);
        long detached = TraceRetirement ? Stopwatch.GetTimestamp() : 0;
        DiscardScene();
        if (TraceRetirement) LogRetirement(started, detached, Stopwatch.GetTimestamp());
    }

    private void LogRetirement(long started, long detached, long finished)
    {
        double detach = Stopwatch.GetElapsedTime(started, detached).TotalMilliseconds;
        double free = Stopwatch.GetElapsedTime(detached, finished).TotalMilliseconds;
        GD.Print(FormattableString.Invariant($"Voyage retire path={_path} frame={Engine.GetProcessFrames()} start_qpc={started} end_qpc={finished} detach_ms={detach:F3} free_ms={free:F3} unix_ms={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}"));
    }

    public void ReenterTree(ulong physicsFrame)
    {
        if (State == Phase.Installed) _installedAt = physicsFrame;
    }

    public void LeaveTree(SceneTree tree)
    {
        if (HasScene && State != Phase.Installed) DiscardScene();
        Drain(tree);
    }

    internal void Drain(SceneTree tree)
    {
        if (State != Phase.Reading) return;
        _read.Release(tree);
        _read = null;
        State = Phase.Unloaded;
    }

    private void DiscardScene()
    {
        _warmup?.Dispose();
        _warmup = null;
        _assembly?.FreeUnattached();
        _assembly = null;
        if (_scene.GetParent() == null) _scene.Free();
        else _scene.QueueFree();
        ClearScene();
    }

    private void ClearScene()
    {
        _scene = null;
        _collisionPreparation = null;
        _publishedVisibility = false;
        _retirement = null;
        HlodProxy = null;
        State = Phase.Prepared;
    }

    public PackedScene Release()
    {
        if (HasScene) Deactivate();
        RequireState(Phase.Prepared);
        var packed = _packed;
        _packed = null;
        State = Phase.Unloaded;
        return packed;
    }

    public void Retry()
    {
        if (State != Phase.Failed) return;
        Failure = "";
        State = Phase.Unloaded;
    }

    private void Fail(string reason)
    {
        State = Phase.Failed;
        _packed = null;
        Failure = $"{_path} ({reason})";
        GD.PushError($"Cannot stream voyage scene {Failure}.");
    }

    private void RequireState(Phase expected)
    {
        if (State != expected) throw new InvalidOperationException($"Expected voyage scene {_path} to be {expected}, found {State}.");
    }
}

internal sealed class VoyageCollisionPreparation
{
    private const string PhysicsEngineSetting = "physics/3d/physics_engine";
    private const string JoltEngine = "Jolt Physics";
    private const int QueryCapacity = 1;
    private readonly SceneTree _tree;
    private readonly Rid _space;
    private readonly Task _work;

    internal static ConcavePolygonShape3D[] FindShapes(Node3D root)
    {
        if (ProjectSettings.GetSetting(PhysicsEngineSetting).AsString() != JoltEngine) return [];
        var colliders = root.FindChildren("*", nameof(CollisionShape3D), owned: false);
        using var storage = (Godot.Collections.Array)colliders;
        var shapes = new HashSet<ConcavePolygonShape3D>();
        foreach (CollisionShape3D collider in colliders)
            if (!collider.Disabled && collider.Shape is ConcavePolygonShape3D shape) shapes.Add(shape);
        return [.. shapes];
    }

    internal static Task Start(SceneTree tree, ConcavePolygonShape3D[] shapes) => new VoyageCollisionPreparation(tree, shapes)._work;

    private VoyageCollisionPreparation(SceneTree tree, ConcavePolygonShape3D[] shapes)
    {
        _tree = tree;
        _space = PhysicsServer3D.SpaceCreate();
        PhysicsServer3D.SpaceSetActive(_space, false);
        var state = PhysicsServer3D.SpaceGetDirectState(_space);
        if (state == null)
        {
            PhysicsServer3D.FreeRid(_space);
            throw new InvalidOperationException("Could not open an inactive space for voyage collision preparation.");
        }
        _work = Task.Run(() => PrimeShapes(state, shapes));
        tree.ProcessFrame += FinishWhenReady;
        tree.Root.TreeExiting += Finish;
    }

    private static void PrimeShapes(PhysicsDirectSpaceState3D state, ConcavePolygonShape3D[] shapes)
    {
        // Jolt builds and caches the intact mesh on its shape RID when queried, even in an empty space.
        // The worker has sole access to this inactive space. The live space only sees the finished shapes.
        using var query = new PhysicsShapeQueryParameters3D { CollisionMask = 0 };
        foreach (var shape in shapes)
        {
            query.Shape = shape;
            using var hits = (Godot.Collections.Array)state.IntersectShape(query, QueryCapacity);
        }
    }

    private void FinishWhenReady()
    {
        if (_work.IsCompleted) Finish();
    }

    private void Finish()
    {
        _tree.ProcessFrame -= FinishWhenReady;
        _tree.Root.TreeExiting -= Finish;
        try { _work.GetAwaiter().GetResult(); }
        finally { PhysicsServer3D.FreeRid(_space); }
    }
}
