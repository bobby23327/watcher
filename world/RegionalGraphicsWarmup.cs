using Godot;
using System;

internal sealed class RegionalGraphicsWarmup : IDisposable
{
    private enum State { Ready, Queued, Drawing, Complete, Disposed }

    private const int MaxMeshInstancesPerDraw = 6;
    private const int MaxMeshSurfacesPerDraw = 12;
    private const uint WorldGeometryLayer = 1;

    private Node _host;
    private RegionalGraphicsSources _sources;
    private RegionalGraphicsProbe _probe;
    private State _state;
    private int _nextMesh, _nextSurface, _nextVolume;

    internal bool IsComplete => _state == State.Complete;
    internal bool CanAdvance => _state == State.Ready;

    internal static bool Supported => DisplayServer.GetName() != "headless" &&
        RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && RenderingServer.GetRenderingDevice() != null;

    private RegionalGraphicsWarmup(Node host, RegionalGraphicsSources sources = null)
    {
        _host = host;
        _sources = sources;
        _state = sources == null || sources.IsEmpty ? State.Complete : State.Ready;
    }

    internal static RegionalGraphicsWarmup Create(Node host, Node3D source)
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireHost(host);
        return new(host, Supported ? RegionalGraphicsSources.Read(source) : null);
    }

    internal static RegionalGraphicsWarmup CreateVoxelGiSeed(Node host, VoxelGIData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        RequireHost(host);
        if (!Supported) return new(host);
        if (!data.GetBounds().HasVolume()) throw new ArgumentException("The VoxelGI seed must contain baked data.", nameof(data));
        var sources = new RegionalGraphicsSources();
        sources.Volumes.Add(new(data, Transform3D.Identity, WorldGeometryLayer));
        return new(host, sources);
    }

    private static void RequireHost(Node host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.IsInsideTree() || host.IsQueuedForDeletion())
            throw new ArgumentException("Regional graphics preparation requires an active viewport host.", nameof(host));
    }

    internal void Advance()
    {
        if (!CanAdvance) throw new InvalidOperationException($"Regional graphics preparation cannot advance from {_state}.");
        RequireHost(_host);
        var root = _host.GetTree().Root;
        if (_probe == null) CreateProbe(root);
        _probe.ClearMeshes();
        bool drawMeshes = _nextVolume >= _sources.Volumes.Count;
        _probe.Frame(drawMeshes ? PrepareMeshBatch() : PrepareVolume(), drawMeshes);
        if (_probe.View.Msaa3D != root.Msaa3D) _probe.View.Msaa3D = root.Msaa3D;
        _state = State.Queued;
        _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void CreateProbe(Viewport root)
    {
        _probe = new(root, _sources);
        _host.AddChild(_probe.View, true);
        _probe.View.TreeExiting += ViewExiting;
        RenderingServer.FramePreDraw += FrameDrawing;
        RenderingServer.FramePostDraw += FrameDrawn;
    }

    private Aabb PrepareVolume()
    {
        var volume = _sources.Volumes[_nextVolume++];
        _probe.AddVolume(volume);
        return volume.Bounds;
    }

    private Aabb PrepareMeshBatch()
    {
        int passes = 0;
        Aabb bounds = default;
        for (int count = 0; count < MaxMeshInstancesPerDraw && _nextMesh < _sources.Meshes.Count; count++)
        {
            var next = _sources.Meshes[_nextMesh];
            int fits = (MaxMeshSurfacesPerDraw - passes) / next.PassesPerSurface;
            int remaining = next.SurfaceCount - _nextSurface;
            if (fits == 0 || (count != 0 && _nextSurface == 0 &&
                remaining * next.PassesPerSurface <= MaxMeshSurfacesPerDraw && fits < remaining)) break;
            int take = Math.Min(fits, remaining);
            _probe.AddMesh(next, _nextSurface, take);
            bounds = count == 0 ? next.Bounds : bounds.Merge(next.Bounds);
            passes += take * next.PassesPerSurface;
            _nextSurface += take;
            if (_nextSurface != next.SurfaceCount) continue;
            _nextMesh++;
            _nextSurface = 0;
        }
        return bounds;
    }

    private void FrameDrawing()
    {
        if (_state == State.Queued) _state = State.Drawing;
    }

    private void FrameDrawn()
    {
        if (_state != State.Drawing) return;
        _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _state = _nextVolume == _sources.Volumes.Count && _nextMesh == _sources.Meshes.Count ? State.Complete : State.Ready;
    }

    private void ViewExiting()
    {
        DisconnectDrawSignals();
        _probe.ReleaseVolumes();
        ClearReferences();
    }

    private void DisconnectDrawSignals()
    {
        RenderingServer.FramePreDraw -= FrameDrawing;
        RenderingServer.FramePostDraw -= FrameDrawn;
    }

    public void Dispose()
    {
        if (_state == State.Disposed) return;
        if (_probe != null)
        {
            DisconnectDrawSignals();
            _probe.View.TreeExiting -= ViewExiting;
            _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _probe.ReleaseVolumes();
            _probe.View.QueueFree();
        }
        ClearReferences();
    }

    private void ClearReferences()
    {
        _state = State.Disposed;
        _probe = null;
        _host = null;
        _sources = null;
    }
}
