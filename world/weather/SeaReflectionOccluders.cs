using Godot;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

internal sealed class SeaReflectionOccluders : IDisposable
{
    internal static readonly StringName Group = "sea_reflection_occluder";
    private static readonly StringName IgnoreBaseCap = "sea_reflection_ignore_base_cap";
    private const double CaptureBudgetMilliseconds = 0.75;
    private const int MaximumCapturesPerSlice = 4;

    private sealed class Source(MeshInstance3D node)
    {
        public MeshInstance3D Node { get; } = node;
        private Mesh _mesh;
        private CoastalMeshGeometry _geometry;
        private CoastalMeshGeometry.Revision _revision;
        private Transform3D _pose;
        public Lazy<SeaReflectionRaster> Raster { get; private set; }

        public bool Observe(Transform3D coastFromWorld, List<Lazy<SeaReflectionRaster>> retired)
        {
            if (!Node.IsVisibleInTree())
            {
                if (_revision == null) return false;
                _revision = null;
                Retire(retired);
                return true;
            }
            var mesh = Node.Mesh;
            if (_mesh != mesh)
            {
                _mesh = mesh;
                _geometry = mesh == null ? null : CoastalMeshGeometry.For(mesh);
            }
            var revision = _geometry?.Current;
            var pose = revision == null ? _pose : coastFromWorld * Node.GlobalTransform;
            bool moved = !_pose.IsEqualApprox(pose);
            if (_revision == revision && !moved) return false;
            Retire(retired);
            _revision = revision;
            if (moved) _pose = pose;
            return true;
        }

        public bool NeedsCapture => Raster == null && _revision != null;

        public Lazy<SeaReflectionRaster> Capture(CancellationToken cancellation)
        {
            if (!_pose.IsFinite()) throw new InvalidOperationException("A sea reflection caster needs a finite pose.");
            var capture = new ReflectionFaces(_mesh, _geometry, _revision);
            var pose = _pose;
            float cutoff = CaptureCutoff();
            Raster = new(() => Rasterize(capture, pose, cutoff, cancellation));
            return Raster;
        }

        private float CaptureCutoff()
        {
            for (Node branch = Node; branch != null; branch = branch.GetParent())
            {
                if (branch.GetMeta(IgnoreBaseCap, false).AsBool())
                    return _mesh.GetAabb().Position.Y;
            }
            return float.NegativeInfinity;
        }

        private static SeaReflectionRaster Rasterize(ReflectionFaces faces, Transform3D pose, float cutoff, CancellationToken cancellation)
        {
            var raster = new SeaReflectionRaster();
            bool finished = false;
            try
            {
                if (faces.TryRead(cancellation, out var triangles)) raster.Add(triangles, pose, cutoff, cancellation);
                finished = true;
                return raster;
            }
            finally
            {
                if (!finished) raster.Dispose();
            }
        }

        public bool Retire(List<Lazy<SeaReflectionRaster>> retired)
        {
            if (Raster == null) return false;
            retired.Add(Raster);
            Raster = null;
            return true;
        }
    }

    private readonly Node3D _sea;
    private readonly SceneTree _tree;
    private readonly ShaderMaterial[] _materials;
    private Dictionary<MeshInstance3D, Source> _sources = new();
    private Dictionary<MeshInstance3D, Source> _previousSources = new();
    private readonly List<Lazy<SeaReflectionRaster>> _retired = [];
    private bool _membershipChanged = true;
    private Task _rasterizing;
    private Task<SeaReflectionRaster.Atlas> _building;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SeaReflectionRaster.AtlasBinding _bindings = new();
    private bool _disposed;
    private SeaReflectionRaster.Atlas _atlas;
    private long _revision, _buildingRevision;
    // The materials may still hold a previous world's atlas when the new world has no visible sources.
    private long? _publishedRevision;
    internal int AtlasBuilds { get; private set; }
    internal bool AtlasPending => _publishedRevision != _revision;

    public SeaReflectionOccluders(Node3D sea, params ShaderMaterial[] materials)
    {
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(materials);
        if (!sea.IsInsideTree()) throw new InvalidOperationException("The sea must be in a scene before collecting reflection geometry.");
        if (materials.Length == 0 || Array.Exists(materials, material => material?.Shader == null))
            throw new ArgumentException("Reflection occlusion requires the sea's shader materials.", nameof(materials));
        (_sea, _tree, _materials) = (sea, sea.GetTree(), materials);
        _tree.NodeAdded += OnSceneNodeChanged;
        _tree.NodeRemoved += OnSceneNodeChanged;
    }

    public void Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool changed = _membershipChanged && CollectSources();
        var coastFromWorld = _sea.GlobalTransform.AffineInverse();
        foreach (var source in _sources.Values) changed |= source.Observe(coastFromWorld, _retired);
        if (changed) _revision++;
        PublishReady();
        if (_building != null || !FinishRasterSlice()) return;
        ReleaseRetired(_retired);
        if (!AtlasPending || BeginRasterSlice()) return;
        BeginAtlas();
    }

    private bool FinishRasterSlice()
    {
        if (_rasterizing == null) return true;
        if (!_rasterizing.IsCompleted) return false;
        _rasterizing.GetAwaiter().GetResult();
        _rasterizing = null;
        return true;
    }

    private bool BeginRasterSlice()
    {
        long start = Stopwatch.GetTimestamp();
        var cancellation = _lifetime.Token;
        List<Lazy<SeaReflectionRaster>> slice = null;
        foreach (var source in _sources.Values)
        {
            if (!source.NeedsCapture) continue;
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= CaptureBudgetMilliseconds)
            {
                if (slice == null) return true;
                break;
            }
            slice ??= new(MaximumCapturesPerSlice);
            slice.Add(source.Capture(cancellation));
            if (slice.Count >= MaximumCapturesPerSlice) break;
        }
        if (slice == null) return false;
        // The scene thread reserves work. Reading and triangulating uncached buffers can exceed a whole frame.
        _rasterizing = Task.Run(() =>
        {
            foreach (var snapshot in slice)
            {
                cancellation.ThrowIfCancellationRequested();
                _ = snapshot.Value;
            }
        }, cancellation);
        return true;
    }

    private void BeginAtlas()
    {
        var snapshots = new List<Lazy<SeaReflectionRaster>>(_sources.Count);
        foreach (var source in _sources.Values)
            if (source.Raster is { } raster) snapshots.Add(raster);
        _buildingRevision = _revision;
        var previous = _atlas;
        var cancellation = _lifetime.Token;
        _building = Task.Run(() => SeaReflectionRaster.Atlas.Build(snapshots, previous, cancellation), cancellation);
    }

    private void PublishReady()
    {
        if (_building?.IsCompleted != true) return;
        var completed = _building;
        _building = null;
        var atlas = completed.GetAwaiter().GetResult();
        // Streaming can change the static set during a build. Keep the last complete atlas until the current set is ready.
        if (_buildingRevision != _revision)
        {
            atlas.RecycleExcept(_atlas);
            return;
        }
        bool bound = false;
        try
        {
            _bindings.Bind(atlas.Regions, _materials);
            bound = true;
        }
        finally
        {
            if (!bound) atlas.RecycleExcept(_atlas);
        }
        _atlas?.RecycleExcept(atlas);
        _atlas = atlas;
        _publishedRevision = _buildingRevision;
        AtlasBuilds++;
    }

    private bool CollectSources()
    {
        (_sources, _previousSources) = (_previousSources, _sources);
        var world = _sea.GetWorld3D();
        var roots = _tree.GetNodesInGroup(Group);
        using var rootStorage = (Godot.Collections.Array)roots;
        foreach (var node in roots)
        {
            if (node is MeshInstance3D mesh) AddSource(mesh, world);
            else if (node is Node3D branch) AddBranch(branch, world);
            else throw new InvalidOperationException($"{node.GetPath()} must be a 3D node to cast sea reflection occlusion.");
        }
        bool removedRaster = false;
        foreach (var removed in _previousSources.Values) removedRaster |= removed.Retire(_retired);
        _previousSources.Clear();
        _membershipChanged = false;
        return removedRaster;
    }

    private void AddBranch(Node3D branch, World3D world)
    {
        var meshes = branch.FindChildren("*", "MeshInstance3D", true, false);
        using var meshStorage = (Godot.Collections.Array)meshes;
        foreach (MeshInstance3D mesh in meshes) AddSource(mesh, world);
    }

    private void AddSource(MeshInstance3D mesh, World3D world)
    {
        if (mesh.GetWorld3D() != world || _sources.ContainsKey(mesh)) return;
        _sources.Add(mesh, _previousSources.Remove(mesh, out var source) ? source : new Source(mesh));
    }

    private void OnSceneNodeChanged(Node node)
    {
        if (_membershipChanged) return;
        if (node is MeshInstance3D mesh && _sources.ContainsKey(mesh)) _membershipChanged = true;
        for (var current = node; current != null && !_membershipChanged; current = current.GetParent())
            if (current.IsInGroup(Group)) _membershipChanged = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tree.NodeAdded -= OnSceneNodeChanged;
        _tree.NodeRemoved -= OnSceneNodeChanged;
        foreach (var source in _sources.Values) source.Retire(_retired);
        _sources.Clear();
        _lifetime.Cancel();
        _lifetime.Dispose();
        var atlas = _atlas;
        var build = _building;
        var pending = (Task)build ?? _rasterizing;
        if (pending == null) RecycleOnExit(atlas, build, _retired);
        else _ = pending.ContinueWith(static (job, state) =>
        {
            var (published, result, retired) = ((SeaReflectionRaster.Atlas, Task<SeaReflectionRaster.Atlas>,
                List<Lazy<SeaReflectionRaster>>))state;
            if (job.IsFaulted) GD.PushError(job.Exception.ToString());
            RecycleOnExit(published, result, retired);
        }, (atlas, build, _retired), TaskScheduler.Default);
        _rasterizing = null;
        _building = null;
        _atlas = null;
    }

    private static void RecycleOnExit(SeaReflectionRaster.Atlas atlas, Task<SeaReflectionRaster.Atlas> build,
        List<Lazy<SeaReflectionRaster>> retired)
    {
        if (build?.IsCompletedSuccessfully == true) build.Result.RecycleExcept(atlas);
        atlas?.RecycleExcept(null);
        ReleaseRetired(retired);
    }

    private static void ReleaseRetired(List<Lazy<SeaReflectionRaster>> retired)
    {
        foreach (var raster in retired)
            if (raster.IsValueCreated) raster.Value.Dispose();
        retired.Clear();
    }
}

internal sealed class CoastalMeshGeometry
{
    private const int VerticesPerFace = 3;
    private static readonly ConditionalWeakTable<Mesh, CoastalMeshGeometry> Meshes = new();
    private Revision _current = new();

    private CoastalMeshGeometry(Mesh mesh) => mesh.Changed += Invalidate;

    internal static CoastalMeshGeometry For(Mesh mesh) => Meshes.GetValue(mesh, static source => new(source));

    internal Revision Current => Volatile.Read(ref _current);

    private void Invalidate() => Volatile.Write(ref _current, new Revision());

    internal sealed class Revision
    {
        private Vector3[] _faces;
        private WaterContactVolume.ContactSurface? _contact;
        internal Vector3[] Cached => Volatile.Read(ref _faces);
        internal Vector3[] Remember(Vector3[] faces) => Interlocked.CompareExchange(ref _faces, faces, null) ?? faces;
        internal Vector3[] Read(Mesh mesh) => Cached ?? Remember(mesh.GetFaces());

        internal WaterContactVolume.ContactSurface ContactSurface(Mesh mesh, Aabb bounds) =>
            _contact ??= MeasureSolid(Read(mesh), bounds);
    }

    private static WaterContactVolume.ContactSurface MeasureSolid(Vector3[] faces, Aabb bounds)
    {
        var center = bounds.GetCenter();
        double volume = 0;
        for (int index = 0; index < faces.Length; index += VerticesPerFace)
            volume += (faces[index] - center).Dot((faces[index + 1] - center).Cross(faces[index + 2] - center));
        if (!double.IsFinite(volume) || volume == 0)
            throw new InvalidOperationException("A water contact mesh must bound an oriented solid.");
        return new(faces, bounds, volume > 0);
    }
}

internal sealed class ReflectionFaces
{
    private const int VerticesPerFace = 3;
    private const int StripPrefixVertices = VerticesPerFace - 1;
    private static readonly StringName Primitive = "primitive", Format = "format";
    private static readonly StringName VertexCount = "vertex_count", IndexCount = "index_count";
    private readonly Mesh _mesh;
    private readonly CoastalMeshGeometry _owner;
    private readonly CoastalMeshGeometry.Revision _revision;
    private readonly Rid _rid;
    private readonly Surface[] _layout;

    private readonly record struct Surface(Mesh.PrimitiveType Primitive, Mesh.ArrayFormat Format, int Vertices, int Indices)
    {
        internal bool Indexed => (Format & Mesh.ArrayFormat.FormatIndex) != 0;
        internal int FaceVertices
        {
            get
            {
                if ((Format & Mesh.ArrayFormat.FlagUsesEmptyVertexArray) != 0) return 0;
                int count = Indexed ? Indices : Vertices;
                return Primitive switch
                {
                    Mesh.PrimitiveType.Triangles when count % VerticesPerFace == 0 => count,
                    Mesh.PrimitiveType.TriangleStrip when count >= VerticesPerFace => (count - StripPrefixVertices) * VerticesPerFace,
                    _ => 0
                };
            }
        }
    }

    internal ReflectionFaces(Mesh mesh, CoastalMeshGeometry owner, CoastalMeshGeometry.Revision revision)
    {
        (_mesh, _owner, _revision) = (mesh, owner, revision);
        if (revision.Cached != null) return;
        _rid = mesh.GetRid();
        if (mesh is ArrayMesh array) _layout = ArrayLayout(array);
    }

    private static Surface[] ArrayLayout(ArrayMesh mesh)
    {
        var layout = new Surface[mesh.GetSurfaceCount()];
        for (int i = 0; i < layout.Length; i++)
            layout[i] = new(mesh.SurfaceGetPrimitiveType(i), mesh.SurfaceGetFormat(i),
                mesh.SurfaceGetArrayLen(i), mesh.SurfaceGetArrayIndexLen(i));
        return layout;
    }

    private Surface[] ReadRenderLayout()
    {
        if (!_rid.IsValid) return [];
        var layout = new Surface[RenderingServer.MeshGetSurfaceCount(_rid)];
        for (int i = 0; i < layout.Length; i++)
        {
            using var surface = RenderingServer.MeshGetSurface(_rid, i);
            if (_owner.Current != _revision) return [];
            if (surface.Count == 0) throw new InvalidOperationException("Missing sea reflection mesh surface.");
            layout[i] = new((Mesh.PrimitiveType)surface[Primitive].AsInt32(), (Mesh.ArrayFormat)surface[Format].AsInt64(),
                surface[VertexCount].AsInt32(), surface.TryGetValue(IndexCount, out var count) ? count.AsInt32() : 0);
        }
        return layout;
    }

    internal bool TryRead(CancellationToken cancellation, out Vector3[] faces)
    {
        faces = _revision.Cached;
        if (faces != null) return true;
        if (_owner.Current != _revision) return false;
        cancellation.ThrowIfCancellationRequested();
        var layout = _layout ?? ReadRenderLayout();
        int count = 0;
        foreach (var surface in layout) count = checked(count + surface.FaceVertices);
        // The rendering server owns the surface data. Reading by RID avoids mutating the live mesh's triangle cache.
        if (!TryReadFaces(layout, count, cancellation, out faces)) return false;
        GC.KeepAlive(_mesh);
        faces = _revision.Remember(faces);
        return true;
    }

    private bool TryReadFaces(Surface[] layout, int count, CancellationToken cancellation, out Vector3[] faces)
    {
        faces = [];
        if (count == 0) return _owner.Current == _revision;
        var raw = ArrayPool<Vector3>.Shared.Rent(count);
        try
        {
            int start = 0;
            for (int i = 0; i < layout.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                int length = layout[i].FaceVertices;
                if (length == 0) continue;
                if (!TryCopySurface(i, layout[i], raw.AsSpan(start, length))) return false;
                start += length;
            }
            if (_owner.Current != _revision) return false;
            using var triangles = new TriangleMesh();
            // Mesh.GetFaces snaps vertices through TriangleMesh, including close seams between surfaces.
            if (!triangles.CreateFromFaces(raw.AsSpan(0, count)))
                throw new InvalidOperationException("Cannot triangulate sea reflection geometry.");
            faces = triangles.GetFaces();
            return true;
        }
        finally { ArrayPool<Vector3>.Shared.Return(raw); }
    }

    private bool TryCopySurface(int index, Surface surface, Span<Vector3> destination)
    {
        if (_owner.Current != _revision) return false;
        using var arrays = RenderingServer.MeshSurfaceGetArrays(_rid, index);
        if (_owner.Current != _revision) return false;
        if (arrays.Count != (int)Mesh.ArrayType.Max)
            throw new InvalidOperationException("Cannot read sea reflection mesh surface arrays.");
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var indices = surface.Indexed ? arrays[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
        if (vertices.Length != surface.Vertices || (indices != null && indices.Length != surface.Indices))
            throw new InvalidOperationException("Sea reflection mesh surface does not match its captured layout.");
        if (surface.Primitive == Mesh.PrimitiveType.TriangleStrip) CopyStrip(vertices, indices, destination);
        else if (indices == null) vertices.AsSpan().CopyTo(destination);
        else for (int i = 0; i < destination.Length; i++) destination[i] = vertices[indices[i]];
        return true;
    }

    private static void CopyStrip(Vector3[] vertices, int[] indices, Span<Vector3> faces)
    {
        for (int at = 0; at < faces.Length; at += VerticesPerFace)
        {
            int first = at / VerticesPerFace;
            int next = first + 1, last = first + StripPrefixVertices;
            if ((first & 1) != 0) (next, last) = (last, next);
            faces[at] = vertices[indices == null ? first : indices[first]];
            faces[at + 1] = vertices[indices == null ? next : indices[next]];
            faces[at + 2] = vertices[indices == null ? last : indices[last]];
        }
    }
}
