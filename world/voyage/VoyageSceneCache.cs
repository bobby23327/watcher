using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FileAccess = Godot.FileAccess;

internal sealed class VoyageSceneCache
{
    internal const long MiB = 1024L * 1024L;
    private const long DecodedAssetMultiplier = 4;
    private const long UnmappedDependencyBytes = 64 * 1024L;
    internal readonly record struct Dependency(string Path, long Bytes);
    internal sealed record Payload(Dependency[] Dependencies)
    {
        internal long Bytes { get; } = Dependencies.Sum(static dependency => dependency.Bytes);
    }

    internal sealed class Inventory
    {
        private readonly CancellationTokenSource _lifetime = new();
        private readonly SceneTree _tree;
        internal Task<Dictionary<string, Payload>> Work { get; }
        private bool _closed;

        internal Inventory(SceneTree tree, string[] paths)
        {
            _tree = tree;
            var cancellation = _lifetime.Token;
            Work = Task.Run(() => EstimatePayloads(paths, cancellation), cancellation);
            _tree.ProcessFrame += CloseWhenReady;
            _tree.Root.TreeExiting += Stop;
        }

        internal void Cancel()
        {
            if (!_closed) _lifetime.Cancel();
        }

        private void CloseWhenReady()
        {
            if (Work.IsCompleted) Close();
        }

        private void Stop()
        {
            // Native resource metadata access has to finish before Godot tears down its managed bindings.
            Cancel();
            try { Work.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            finally { Close(); }
        }

        private void Close()
        {
            _tree.ProcessFrame -= CloseWhenReady;
            _tree.Root.TreeExiting -= Stop;
            _lifetime.Dispose();
            _closed = true;
        }
    }

    // Godot counts native requests by path. The streamers share one claim and one result.
    internal sealed class Read
    {
        private static readonly Dictionary<string, Read> Pending = new(StringComparer.Ordinal);
        private readonly string _path;
        private int _claims;
        private SceneTree _drainingOn;

        internal PackedScene Scene { get; private set; }
        internal string Failure { get; private set; }
        internal bool Finished { get; private set; }
        internal static int Draining { get; private set; }
        private Read(string path) => _path = path;

        internal static Read Acquire(string path, ResourceLoader.CacheMode cacheMode = ResourceLoader.CacheMode.Reuse)
        {
            if (Pending.TryGetValue(path, out var read))
            {
                read._claims++;
                return read;
            }
            read = new(path) { _claims = 1 };
            Pending.Add(path, read);
            read.Start(cacheMode);
            return read;
        }

        private void Start(ResourceLoader.CacheMode cacheMode)
        {
            Resource primed = null;
            if (VoyageSceneSlot.UsesDummyMeshes && ResourceLoader.Exists(_path))
            {
                primed = VoyageSceneSlot.ReadWithoutRenderingDevice(_path, cacheMode);
                if (primed == null)
                {
                    Finish(null, $"load: {ResourceLoader.ThreadLoadStatus.Failed}");
                    return;
                }
                cacheMode = ResourceLoader.CacheMode.Reuse;
            }
            // In the non-RD path the preloaded resource turns this into a native cache claim.
            var error = ResourceLoader.LoadThreadedRequest(_path, nameof(PackedScene), cacheMode: cacheMode);
            GC.KeepAlive(primed);
            if (error != Error.Ok) Finish(null, $"request: {error}");
        }

        internal void Poll()
        {
            if (Finished) return;
            var status = ResourceLoader.LoadThreadedGetStatus(_path);
            if (status != ResourceLoader.ThreadLoadStatus.InProgress) Collect(status);
        }

        private void Collect(ResourceLoader.ThreadLoadStatus status)
        {
            var resource = status == ResourceLoader.ThreadLoadStatus.InvalidResource ? null : ResourceLoader.LoadThreadedGet(_path);
            if (resource is PackedScene scene) Finish(scene, null);
            else Finish(null, status is ResourceLoader.ThreadLoadStatus.Loaded or ResourceLoader.ThreadLoadStatus.InProgress
                ? "resource is not a PackedScene" : $"load: {status}");
        }

        private void Finish(PackedScene scene, string failure)
        {
            Scene = scene;
            Failure = failure;
            Finished = true;
            StopDraining();
            if (_claims == 0) Pending.Remove(_path);
        }

        internal void Release(SceneTree tree = null)
        {
            if (--_claims != 0) return;
            if (Finished) Pending.Remove(_path);
            else if (_drainingOn == null)
            {
                _drainingOn = tree ?? throw new InvalidOperationException("An unfinished voyage read needs a scene tree to drain.");
                Draining++;
                tree.ProcessFrame += Poll;
                _drainingOn.Root.TreeExiting += DrainAtShutdown;
            }
        }

        private void DrainAtShutdown() => Collect(ResourceLoader.LoadThreadedGetStatus(_path));

        private void StopDraining()
        {
            if (_drainingOn == null) return;
            _drainingOn.ProcessFrame -= Poll;
            _drainingOn.Root.TreeExiting -= DrainAtShutdown;
            _drainingOn = null;
            Draining--;
        }
    }

    private readonly int _capacity;
    private readonly long _byteBudget;
    private readonly long _inactiveByteBudget;
    private readonly LinkedList<Entry> _recency = new();
    private readonly Dictionary<VoyageSceneSlot, LinkedListNode<Entry>> _entries = new();
    private readonly HashSet<VoyageSceneSlot> _held = [];
    private readonly Dictionary<string, int> _dependencyClaims = new(StringComparer.Ordinal);
    private readonly HashSet<string> _inactivePaths = new(StringComparer.Ordinal);
    private Dictionary<string, Payload> _payloads;

    public int Count => _entries.Count;
    public int Hits { get; private set; }
    public int Evictions { get; private set; }
    internal long ResidentBytes { get; private set; }

    public VoyageSceneCache(int capacity, long byteBudget = long.MaxValue, long inactiveByteBudget = long.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteBudget);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inactiveByteBudget);
        _capacity = capacity;
        _byteBudget = byteBudget;
        _inactiveByteBudget = inactiveByteBudget;
    }

    internal void SetPayloads(Dictionary<string, Payload> payloads, IEnumerable<VoyageSceneSlot> occupied)
    {
        if (_payloads != null) throw new InvalidOperationException("Voyage scene payloads are estimated once.");
        _payloads = payloads;
        foreach (var slot in occupied) Hold(slot);
        foreach (var entry in _recency) Hold(entry.Slot);
    }

    internal long Estimate(VoyageSceneSlot slot) => _payloads[slot.ResourcePath].Bytes;

    internal bool TryReserve(VoyageSceneSlot slot)
    {
        if (Estimate(slot) > _byteBudget)
            throw new InvalidDataException($"{slot.ResourcePath} alone exceeds the voyage scene payload budget.");
        while (ResidentBytes + AdditionalBytes(slot) > _byteBudget)
            if (!EvictOldest()) return false;
        Hold(slot);
        return true;
    }

    public bool TryTake(VoyageSceneSlot slot, out PackedScene scene)
    {
        scene = null;
        if (!_entries.Remove(slot, out var node)) return false;
        _recency.Remove(node);
        scene = node.Value.Scene;
        Hits++;
        return true;
    }

    public void Keep(VoyageSceneSlot slot, PackedScene scene)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(scene);
        if (slot.Detail != VoyageSceneSlot.Layer.Near || slot.WantsRead || slot.State != VoyageSceneSlot.Phase.Unloaded)
            throw new InvalidOperationException("A cached voyage scene must be inactive and have no pending load.");
        if (_entries.ContainsKey(slot)) throw new InvalidOperationException("The voyage scene is already cached.");
        _entries.Add(slot, _recency.AddLast(new Entry(slot, scene)));
        while (_entries.Count > _capacity || InactiveBytes() > _inactiveByteBudget) EvictOldest();
    }

    private long InactiveBytes()
    {
        if (_payloads == null) return 0;
        _inactivePaths.Clear();
        long bytes = 0;
        foreach (var entry in _recency)
        foreach (var dependency in _payloads[entry.Slot.ResourcePath].Dependencies)
            if (_inactivePaths.Add(dependency.Path)) bytes += dependency.Bytes;
        return bytes;
    }

    private bool EvictOldest()
    {
        if (_recency.First == null) return false;
        var oldest = _recency.First.Value.Slot;
        _entries.Remove(oldest);
        _recency.RemoveFirst();
        Forget(oldest);
        Evictions++;
        return true;
    }

    private long AdditionalBytes(VoyageSceneSlot slot)
    {
        long bytes = 0;
        foreach (var dependency in _payloads[slot.ResourcePath].Dependencies)
            if (!_dependencyClaims.ContainsKey(dependency.Path)) bytes += dependency.Bytes;
        return bytes;
    }

    private void Hold(VoyageSceneSlot slot)
    {
        if (!_held.Add(slot)) throw new InvalidOperationException($"{slot.ResourcePath} already holds a scene payload.");
        foreach (var dependency in _payloads[slot.ResourcePath].Dependencies)
        {
            int claims = _dependencyClaims.GetValueOrDefault(dependency.Path);
            if (claims == 0) ResidentBytes += dependency.Bytes;
            _dependencyClaims[dependency.Path] = claims + 1;
        }
    }

    internal void Forget(VoyageSceneSlot slot)
    {
        if (!_held.Remove(slot)) return;
        foreach (var dependency in _payloads[slot.ResourcePath].Dependencies)
        {
            int claims = _dependencyClaims[dependency.Path];
            if (claims == 1)
            {
                ResidentBytes -= dependency.Bytes;
                _dependencyClaims.Remove(dependency.Path);
            }
            else _dependencyClaims[dependency.Path] = claims - 1;
        }
    }

    private static Dictionary<string, Payload> EstimatePayloads(string[] scenes, CancellationToken cancellation)
    {
        var assets = new Dictionary<string, (Dependency, string[])>(StringComparer.Ordinal);
        var payloads = new Dictionary<string, Payload>(StringComparer.Ordinal);
        foreach (string scene in scenes)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var dependencies = new List<Dependency>();
            EstimateTree(scene, assets, visited, dependencies, cancellation);
            payloads.Add(scene, new([.. dependencies]));
        }
        return payloads;
    }

    private static void EstimateTree(string path, Dictionary<string, (Dependency Asset, string[] Children)> assets,
        HashSet<string> visited, List<Dependency> dependencies, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!path.StartsWith("res://", StringComparison.Ordinal) || !visited.Add(path)) return;
        if (path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".gd", StringComparison.Ordinal)) return;
        if (!assets.TryGetValue(path, out var source))
        {
            source = (new(path, EstimateBytes(path)), ResourceLoader.Exists(path) ? ResourceLoader.GetDependencies(path) : []);
            assets.Add(path, source);
        }
        dependencies.Add(source.Asset);
        foreach (string child in source.Children) EstimateTree(DependencyPath(child), assets, visited, dependencies, cancellation);
    }

    private static string DependencyPath(string reference)
    {
        int separator = reference.IndexOf("::", StringComparison.Ordinal);
        if (reference.StartsWith("uid://", StringComparison.Ordinal))
        {
            long id = ResourceUid.TextToId(separator < 0 ? reference : reference[..separator]);
            if (ResourceUid.HasId(id)) return ResourceUid.GetIdPath(id);
        }
        return separator < 0 ? reference : reference[(reference.LastIndexOf("::", StringComparison.Ordinal) + 2)..];
    }

    private static long EstimateBytes(string path)
    {
        // Disk payloads undercount decoded geometry, texture storage and staging buffers.
        long length = RemappedLength(path);
        if (length == 0) length = FileLength(path);
        return length == 0 ? UnmappedDependencyBytes : checked(length * DecodedAssetMultiplier);
    }

    private static long RemappedLength(string path)
    {
        string import = path + ".import", remap = path + ".remap";
        bool hasImport = FileAccess.FileExists(import);
        bool hasRemap = !hasImport && FileAccess.FileExists(remap);
        if (!hasImport && !hasRemap) return 0;
        using var config = new ConfigFile();
        if (hasImport && config.Load(import) == Error.Ok)
        {
            long bytes = 0;
            foreach (string key in config.GetSectionKeys("remap"))
                if (key == "path" || key.StartsWith("path.", StringComparison.Ordinal))
                    bytes = Math.Max(bytes, FileLength(config.GetValue("remap", key).AsString()));
            return bytes;
        }
        if (hasRemap && config.Load(remap) == Error.Ok)
            return FileLength(config.GetValue("remap", "path", "").AsString());
        return 0;
    }

    private static long FileLength(string path)
    {
        long length = FileAccess.GetSize(path);
        if (length >= 0) return length;
        if (!FileAccess.FileExists(path)) return 0;
        throw new IOException($"Cannot estimate the voyage asset {path} ({FileAccess.GetOpenError()}).");
    }

    private readonly record struct Entry(VoyageSceneSlot Slot, PackedScene Scene);
}
