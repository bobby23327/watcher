using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

[Tool]
internal partial class DetailSource : Node3D
{
    private static readonly ConditionalWeakTable<Mesh, object> ModifiedMeshes = new();
    internal DetailBinding Binding { get; private set; }
    internal ulong SourceId { get; private set; }
    internal Mesh Mesh { get; private set; }
    internal bool GeometryChanged { get; set; }
    internal bool MeshModified => Mesh != null && ModifiedMeshes.TryGetValue(Mesh, out _);
    internal event Action<DetailSource> Invalidated;

    internal void Track(DetailBinding binding)
    {
        Binding = binding;
        SourceId = binding.Node.GetInstanceId();
        binding.Node.VisibilityChanged += Invalidate;
        CheckMesh();
    }

    internal void CheckMesh()
    {
        var mesh = Binding.Node.Mesh;
        if (mesh == Mesh) return;
        if (Mesh != null) Mesh.Changed -= OnGeometryChanged;
        Mesh = mesh;
        if (Mesh != null) Mesh.Changed += OnGeometryChanged;
        GeometryChanged = true;
        Invalidate();
    }

    internal void StopTracking()
    {
        if (GodotObject.IsInstanceValid(Binding.Node)) Binding.Node.VisibilityChanged -= Invalidate;
        if (Mesh != null) Mesh.Changed -= OnGeometryChanged;
        QueueFree();
    }

    public override void _Ready()
    {
        SetNotifyTransform(true);
        Invalidate();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged) Invalidate();
    }

    private void OnGeometryChanged()
    {
        ModifiedMeshes.GetValue(Mesh, static _ => new object());
        GeometryChanged = true;
        Invalidate();
    }

    private void Invalidate() => Invalidated?.Invoke(this);
}

internal enum CoastRole { Basalt, Apron, Foundation, Steps, Piles, Steel }

internal readonly record struct DetailBinding(MeshInstance3D Node, Node Host, CoastRole Role)
{
    private static readonly (StringName Group, CoastRole Role)[] Roles =
    {
        ("detail_basalt", CoastRole.Basalt), ("detail_apron", CoastRole.Apron),
        ("detail_foundation", CoastRole.Foundation), ("detail_steps", CoastRole.Steps),
        ("detail_piles", CoastRole.Piles), ("detail_steel", CoastRole.Steel)
    };

    public static Dictionary<ulong, DetailBinding> Discover(Node3D generator)
    {
        var found = new Dictionary<ulong, DetailBinding>();
        var station = generator.GetParent();
        foreach (var (group, role) in Roles)
            foreach (var host in generator.GetTree().GetNodesInGroup(group))
            {
                if (!station.IsAncestorOf(host) || host.IsQueuedForDeletion()) continue;
                if (host is MeshInstance3D single) Add(new(single, host, role), found);
                else
                    foreach (MeshInstance3D child in host.FindChildren("*", "MeshInstance3D", true, false))
                        Add(new(child, host, role), found);
            }
        return found;
    }

    private static void Add(DetailBinding binding, Dictionary<ulong, DetailBinding> found)
    {
        if (!found.TryAdd(binding.Node.GetInstanceId(), binding))
            throw new InvalidOperationException($"Ambiguous coastal detail role at {binding.Node.GetPath()}.");
    }

    public static DetailBinding? ForAddedMesh(MeshInstance3D mesh, Node station)
    {
        DetailBinding? binding = null;
        for (var host = (Node)mesh; host != station; host = host.GetParent())
        {
            if (host != mesh && host is MeshInstance3D) continue;
            foreach (var (group, role) in Roles)
            {
                if (!host.IsInGroup(group)) continue;
                if (binding.HasValue) throw new InvalidOperationException($"Ambiguous coastal detail role at {mesh.GetPath()}.");
                binding = new(mesh, host, role);
            }
        }
        return binding;
    }

    public DetailInput? Read(Node station, Transform3D worldToGenerator, Mesh mesh)
    {
        if (mesh == null || !Node.IsVisibleInTree() || Node.IsQueuedForDeletion()) return null;
        string finish = Host.GetMeta("detail_finish", "").AsString();
        string joints = Host.GetMeta("detail_joint_finishes", "").AsString();
        if (Role != CoastRole.Steel && finish.Length > 0 && !HasFinish(mesh, finish)) return null;
        var pose = worldToGenerator * Node.GlobalTransform;
        if (!pose.IsFinite() || pose.Basis.Determinant() == 0)
            throw new InvalidOperationException($"Coastal detail source {Node.GetPath()} has singular scale.");
        return new(Role, Node, mesh, pose, finish, joints, station.GetPathTo(Node).ToString());
    }

    private static bool HasFinish(Mesh mesh, string finish)
    {
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            if (mesh.SurfaceGetMaterial(i)?.ResourceName == finish) return true;
        return false;
    }
}

internal readonly record struct DetailInput(CoastRole Role, MeshInstance3D Node, Mesh Mesh, Transform3D Pose, string Finish, string JointFinishes, string SitePath)
{
    public bool SupportsContacts => Role is CoastRole.Basalt or CoastRole.Apron;
    public bool RequiresContactSupport => Role is CoastRole.Apron or CoastRole.Foundation or CoastRole.Steps;
    public Aabb Bounds => Pose * Mesh.GetAabb();

    public List<DetailFace> Faces(string finish)
    {
        var faces = new List<DetailFace>();
        bool mirrored = Pose.Basis.Determinant() < 0;
        var materials = finish.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (int surface = 0; surface < Mesh.GetSurfaceCount(); surface++)
        {
            if (materials.Length > 0 && Array.IndexOf(materials, Mesh.SurfaceGetMaterial(surface)?.ResourceName) < 0) continue;
            if (Mesh is ArrayMesh mesh && mesh.SurfaceGetPrimitiveType(surface) != Godot.Mesh.PrimitiveType.Triangles) continue;
            if (Mesh is PointMesh) continue;
            using var arrays = Mesh.SurfaceGetArrays(surface);
            var vertices = arrays[(int)Godot.Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Godot.Mesh.ArrayType.Index].AsInt32Array();
            int count = indices.Length > 0 ? indices.Length : vertices.Length;
            if (count % 3 != 0) throw new InvalidOperationException($"Invalid triangle surface at {Node.GetPath()}.");
            for (int i = 0; i < vertices.Length; i++) vertices[i] = Pose * vertices[i];
            for (int i = 0; i < count; i += 3)
            {
                var f = indices.Length == 0 ? new DetailFace(vertices[i], vertices[i + 1], vertices[i + 2])
                    : new DetailFace(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
                faces.Add(mirrored ? new(f.A, f.C, f.B) : f);
            }
        }
        return faces;
    }
}

internal sealed class CoastGround
{
    private const float CellSize = 1.25f, MinUp = 0.55f, EdgeTolerance = 0.00002f;
    private readonly Dictionary<Vector2I, List<DetailFace>> _cells = new();
    private readonly Dictionary<Vector2I, ulong> _stamps = new();

    public CoastGround(List<DetailFace> faces)
    {
        foreach (var f in faces)
        {
            if (f.Normal.Y < MinUp) continue;
            ulong stamp = DetailStamp.Point(DetailStamp.Point(DetailStamp.Point(DetailStamp.Offset, f.A), f.B), f.C);
            var lo = Cell(f.A.Min(f.B).Min(f.C));
            var hi = Cell(f.A.Max(f.B).Max(f.C));
            for (int x = lo.X; x <= hi.X; x++)
                for (int z = lo.Y; z <= hi.Y; z++)
                {
                    var key = new Vector2I(x, z);
                    if (!_cells.TryGetValue(key, out var bucket)) _cells[key] = bucket = new();
                    bucket.Add(f);
                    _stamps[key] = unchecked(_stamps.GetValueOrDefault(key) + stamp);
                }
        }
    }

    private static Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Z / CellSize));
    private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);

    public ulong? RegionStamp(Aabb region)
    {
        var lo = Cell(region.Position); var hi = Cell(region.End);
        ulong? stamp = null;
        for (int x = lo.X; x <= hi.X; x++)
        for (int z = lo.Y; z <= hi.Y; z++)
            if (_stamps.TryGetValue(new(x, z), out ulong cell))
                stamp = DetailStamp.Mix(stamp ?? DetailStamp.Offset, cell);
        return stamp;
    }

    public float Height(Vector3 p)
    {
        float top = float.NegativeInfinity;
        if (!_cells.TryGetValue(Cell(p), out var faces)) return top;
        foreach (var f in faces)
        {
            Vector2 ab = Xz(f.B - f.A), ac = Xz(f.C - f.A), delta = Xz(p - f.A);
            float determinant = ab.Cross(ac);
            float u = delta.Cross(ac) / determinant, v = ab.Cross(delta) / determinant;
            if (Mathf.Min(u, Mathf.Min(v, 1 - u - v)) >= -EdgeTolerance)
                top = Mathf.Max(top, f.A.Y + u * (f.B.Y - f.A.Y) + v * (f.C.Y - f.A.Y));
        }
        return top;
    }
}
