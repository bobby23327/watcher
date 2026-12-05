using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageSceneCache
{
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
    private readonly LinkedList<Entry> _recency = new();
    private readonly Dictionary<VoyageSceneSlot, LinkedListNode<Entry>> _entries = new();

    public int Count => _entries.Count;
    public int Hits { get; private set; }
    public int Evictions { get; private set; }

    public VoyageSceneCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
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
        if (_entries.Count <= _capacity) return;
        _entries.Remove(_recency.First.Value.Slot);
        _recency.RemoveFirst();
        Evictions++;
    }

    private readonly record struct Entry(VoyageSceneSlot Slot, PackedScene Scene);
}
