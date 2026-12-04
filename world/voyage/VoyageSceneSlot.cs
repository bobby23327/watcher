using Godot;
using System;
using System.Diagnostics;
using System.IO;

internal sealed class VoyageSceneSlot
{
    public enum Phase { Unloaded, Reading, Prepared, Staged, Installing, AwaitingGraphics, Warming, Installed, Retiring, Failed }
    public enum Layer { Near, Proxy }
    public enum GraphicsPreparation { Immediate, Warmup }

    private static readonly bool TraceRetirement = Array.IndexOf(OS.GetCmdlineUserArgs(), "trace-coast-retirement") >= 0;

    private readonly string _path;
    private readonly IslandVisualTier _visualTier;
    private PackedScene _packed;
    private Node3D _scene;
    private VoyageSceneAssembly _assembly;
    private RegionalGraphicsWarmup _warmup;
    private GraphicsPreparation _graphicsPreparation;
    private ulong _installedAt;
    public Phase State { get; private set; }
    public Layer Detail { get; }
    public string Failure { get; private set; } = "";
    public bool Available => State == Phase.Installed && CollisionAvailable;
    public bool CollisionAvailable => (State is Phase.AwaitingGraphics or Phase.Warming or Phase.Installed) &&
        _scene.IsInsideTree() && Engine.GetPhysicsFrames() > _installedAt;
    public bool HasScene => State is Phase.Staged or Phase.Installing or Phase.AwaitingGraphics or Phase.Warming or Phase.Installed or Phase.Retiring;
    public bool HasAsset => State == Phase.Prepared || HasScene;
    public bool CanInstall => State is Phase.Prepared or Phase.Staged or Phase.Installing or Phase.AwaitingGraphics ||
        State == Phase.Warming && (_warmup.CanAdvance || _warmup.IsComplete);
    public bool Presented => State == Phase.Installed && _scene.Visible;
    public bool WantsRead { get; set; }
    public bool WantsEntry { get; set; }
    public float Priority { get; set; }
    public bool Show { get; set; } = true;
    public Vector2 Center { get; }
    internal IslandHlodProxy HlodProxy { get; private set; }
    internal static int PendingReadDrains { get; private set; }

    public VoyageSceneSlot(string path, Vector2 center, Layer detail, IslandVisualTier visualTier = IslandVisualTier.None)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("A voyage scene slot needs a resource path.");
        _path = path;
        _visualTier = visualTier;
        Center = center;
        Detail = detail;
    }

    public void Request()
    {
        RequireState(Phase.Unloaded);
        var error = ResourceLoader.LoadThreadedRequest(_path, "PackedScene");
        if (error == Error.Ok) State = Phase.Reading;
        else Fail($"request: {error}");
    }

    public void Poll()
    {
        RequireState(Phase.Reading);
        var status = ResourceLoader.LoadThreadedGetStatus(_path);
        if (status == ResourceLoader.ThreadLoadStatus.InProgress) return;
        var resource = status == ResourceLoader.ThreadLoadStatus.InvalidResource ? null : ResourceLoader.LoadThreadedGet(_path);
        if (status != ResourceLoader.ThreadLoadStatus.Loaded)
        {
            Fail($"load: {status}");
            return;
        }
        _packed = resource as PackedScene;
        if (_packed is null) Fail("resource is not a PackedScene");
        else State = Phase.Prepared;
    }

    public void Reuse(PackedScene packed)
    {
        RequireState(Phase.Unloaded);
        ArgumentNullException.ThrowIfNull(packed);
        _packed = packed;
        State = Phase.Prepared;
    }

    public void Stage(Vector2 origin, GraphicsPreparation graphicsPreparation = GraphicsPreparation.Immediate)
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
            if (scene is IVoyageBatchedScene batched) _assembly = batched.BeginAssembly();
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
        if (!_assembly.AttachNext()) return false;
        if (!_assembly.RetireInBatches) _assembly = null;
        return true;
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
        if (_scene.IsInsideTree()) _scene.ResetPhysicsInterpolation();
    }

    public void ApplyVisibility()
    {
        if (State == Phase.Installed && _scene.Visible != Show) _scene.Visible = Show;
    }

    public bool NeedsReveal(bool show) => show && State == Phase.Installed && !_scene.Visible;

    internal bool RetireStep()
    {
        if (State == Phase.Installed && _assembly?.RetireInBatches == true)
        {
            _scene.Hide();
            _scene.ProcessMode = Node.ProcessModeEnum.Disabled;
            State = Phase.Retiring;
            return false;
        }
        if (State == Phase.Retiring)
        {
            if (!_assembly.RetireNext()) return false;
            _assembly = null;
        }
        Deactivate();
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
        if (State != Phase.Reading) return;
        State = Phase.Unloaded;
        DrainAbandonedRead(tree, _path);
    }

    internal static void DrainAbandonedRead(SceneTree tree, string path)
    {
        // The tree can collect this claim after the slot is freed or has started another read.
        PendingReadDrains++;
        tree.ProcessFrame += PollUntilFinished;

        void PollUntilFinished()
        {
            var status = ResourceLoader.LoadThreadedGetStatus(path);
            if (status == ResourceLoader.ThreadLoadStatus.InProgress) return;
            tree.ProcessFrame -= PollUntilFinished;
            PendingReadDrains--;
            if (status != ResourceLoader.ThreadLoadStatus.InvalidResource) ResourceLoader.LoadThreadedGet(path);
        }
    }

    internal void Drain(SceneTree tree)
    {
        if (State != Phase.Reading) return;
        // Consume the engine request after a scene switch without blocking teardown.
        PendingReadDrains++;
        tree.ProcessFrame += PollUntilFinished;

        void PollUntilFinished()
        {
            if (State == Phase.Reading) Poll();
            if (State == Phase.Reading) return;
            tree.ProcessFrame -= PollUntilFinished;
            PendingReadDrains--;
        }
    }

    private void DiscardScene()
    {
        _warmup?.Dispose();
        _warmup = null;
        _assembly?.FreeUnattached();
        _assembly = null;
        if (_scene.GetParent() == null) _scene.Free();
        else _scene.QueueFree();
        _scene = null;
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
