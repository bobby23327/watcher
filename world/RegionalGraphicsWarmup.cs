using Godot;
using System;

internal sealed class RegionalGraphicsWarmup : IDisposable
{
    internal enum Pacing { Standard, SingleSurface }
    private enum State { Ready, Queued, Drawing, Complete, Disposed }

    private const int MaxMeshInstancesPerDraw = 6;
    private const int MaxMeshSurfacesPerDraw = 12;
    private const uint WorldGeometryLayer = 1;
    private static readonly Aabb SampleBounds = new(-Vector3.One, 2f * Vector3.One);

    private Node _host;
    private RegionalGraphicsSources _sources;
    private RegionalGraphicsProbe _probe;
    private SubViewport _reflection;
    private readonly Pacing _pacing;
    private readonly ModelPaint _paint;
    private readonly ModelPaintPrograms.Retention _paintPrograms;
    private State _state;
    private int _nextMesh, _nextSurface, _nextVolume, _nextSample;

    internal bool IsComplete => _state == State.Complete;
    internal bool CanAdvance => _state == State.Ready;

    internal static bool Supported => DisplayServer.GetName() != "headless" &&
        RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && RenderingServer.GetRenderingDevice() != null;

    private RegionalGraphicsWarmup(Node host, RegionalGraphicsSources sources = null, Pacing pacing = Pacing.Standard,
        ModelPaint paint = null)
    {
        _host = host;
        _sources = sources;
        _pacing = pacing;
        _paint = paint;
        _paintPrograms = paint?.CreateProgramRetention();
        _state = sources == null || sources.IsEmpty ? State.Complete : State.Ready;
    }

    internal static RegionalGraphicsWarmup Create(Node host, Node3D source, Pacing pacing = Pacing.Standard)
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireHost(host);
        return new(host, Supported ? RegionalGraphicsSources.Read(source) : null, pacing);
    }

    internal static RegionalGraphicsWarmup CreateStructure(Node host, PackedScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        RequireHost(host);
        if (!Supported) return new(host);
        var paint = host.GetNodeOrNull<ModelPaint>("/root/ModelPaint");
        return new(host, RegionalGraphicsSources.ReadStructure(scene), Pacing.SingleSurface, paint);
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
        ClearReflection();
        _probe.ClearMeshes();
        _state = State.Queued;
        if (_nextSample < _sources.Samples.Count)
        {
            PrepareSample();
            return;
        }
        bool drawMeshes = _nextVolume >= _sources.Volumes.Count;
        _probe.Frame(drawMeshes ? PrepareMeshBatch() : PrepareVolume(), drawMeshes);
        if (_probe.View.Msaa3D != root.Msaa3D) _probe.View.Msaa3D = root.Msaa3D;
        _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void PrepareSample()
    {
        var source = _sources.Samples[_nextSample++];
        var sample = source.CreateProbe();
        if (source.Reflection)
        {
            _reflection = VoyageStructureReflection.DrawWarmup(_host, sample);
            return;
        }
        _probe.AddGeometry(sample);
        _probe.Frame(SampleBounds, drawShadows: true);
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
        int passBudget = _pacing == Pacing.SingleSurface ? 1 : MaxMeshSurfacesPerDraw;
        Aabb bounds = default;
        for (int count = 0; count < MaxMeshInstancesPerDraw && _nextMesh < _sources.Meshes.Count; count++)
        {
            var next = _sources.Meshes[_nextMesh];
            int remaining = next.SurfaceCount - _nextSurface;
            int take = TakeSurfaces(next, remaining, ref passBudget, count == 0);
            if (take == 0) break;
            _probe.AddMesh(next, _nextSurface, take);
            bounds = count == 0 ? next.Bounds : bounds.Merge(next.Bounds);
            _nextSurface += take;
            if (_nextSurface != next.SurfaceCount) break;
            _nextMesh++;
            _nextSurface = 0;
        }
        return bounds;
    }

    private int TakeSurfaces(RegionalGraphicsSources.MeshSource source, int remaining, ref int budget, bool first)
    {
        int count = 0, passes = 0;
        while (count < remaining && passes < budget)
        {
            int cost = source.CountPasses(_nextSurface + count);
            if (cost > budget - passes && !(first && count == 0)) break;
            passes += cost;
            count++;
        }
        budget -= passes;
        return count;
    }

    private void FrameDrawing()
    {
        if (_state == State.Queued) _state = State.Drawing;
    }

    private void FrameDrawn()
    {
        if (_state != State.Drawing) return;
        _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        ClearReflection();
        if (_probe.Meshes is { } meshes) _paint?.RetainBoundPrograms(meshes, _paintPrograms);
        _state = _nextVolume == _sources.Volumes.Count && _nextMesh == _sources.Meshes.Count &&
            _nextSample == _sources.Samples.Count ? State.Complete : State.Ready;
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
        ClearReflection();
        _paintPrograms?.Dispose();
        _state = State.Disposed;
        _probe = null;
        _host = null;
        _sources = null;
    }

    private void ClearReflection()
    {
        if (GodotObject.IsInstanceValid(_reflection)) _reflection.QueueFree();
        _reflection = null;
    }
}
