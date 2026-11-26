using Godot;
using System;
using System.Collections.Generic;

internal enum CoastRole { Basalt, Apron, Foundation, Steps, Piles, Steel }
internal readonly record struct DetailInput(CoastRole Role, MeshInstance3D Node, Mesh Mesh, Transform3D Pose, string Finish, string JointFinishes, string SitePath)
{
    public bool SupportsContacts => Role is CoastRole.Basalt or CoastRole.Apron;
    public Aabb Bounds => Pose * Mesh.GetAabb();
    public static readonly (string Group, CoastRole Role)[] Roles =
    {
        ("detail_basalt", CoastRole.Basalt), ("detail_apron", CoastRole.Apron),
        ("detail_foundation", CoastRole.Foundation), ("detail_steps", CoastRole.Steps),
        ("detail_piles", CoastRole.Piles), ("detail_steel", CoastRole.Steel)
    };

    public static Dictionary<ulong, DetailInput> Discover(Node3D generator)
    {
        var found = new Dictionary<ulong, DetailInput>();
        var station = generator.GetParent();
        foreach (var (group, role) in Roles)
            foreach (var host in generator.GetTree().GetNodesInGroup(group))
            {
                if (!station.IsAncestorOf(host) || host.IsQueuedForDeletion()) continue;
                string finish = host.GetMeta("detail_finish", "").AsString();
                string joints = host.GetMeta("detail_joint_finishes", "").AsString();
                if (host is MeshInstance3D single) Add(single, role, finish, joints, generator, found);
                else
                    foreach (MeshInstance3D child in host.FindChildren("*", "MeshInstance3D", true, false))
                        Add(child, role, finish, joints, generator, found);
            }
        return found;
    }

    private static void Add(MeshInstance3D node, CoastRole role, string finish, string joints, Node3D generator,
        Dictionary<ulong, DetailInput> found)
    {
        if (node.Mesh == null || !node.IsVisibleInTree() || node.IsQueuedForDeletion()) return;
        if (role != CoastRole.Steel && finish.Length > 0 && !HasFinish(node.Mesh, finish)) return;
        var pose = generator.GlobalTransform.AffineInverse() * node.GlobalTransform;
        if (!pose.IsFinite() || pose.Basis.Determinant() == 0)
            throw new InvalidOperationException($"Coastal detail source {node.GetPath()} has singular scale.");
        if (!found.TryAdd(node.GetInstanceId(), new(role, node, node.Mesh, pose, finish, joints, generator.GetParent().GetPathTo(node).ToString())))
            throw new InvalidOperationException($"Ambiguous coastal detail role at {node.GetPath()}.");
    }

    private static bool HasFinish(Mesh mesh, string finish)
    {
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            if (mesh.SurfaceGetMaterial(i)?.ResourceName == finish) return true;
        return false;
    }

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
