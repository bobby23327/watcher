using Godot;
using System;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

public partial class WindowGeology : RefCounted
{
    private const float DegenerateAreaSquared = 0.000000001f;

    public void Build(Node3D parent, Godot.Collections.Array<GDictionary> rocks, Material material)
        => BuildWithCollision(parent, rocks, material, null);

    internal static void BuildWithCollision(Node3D parent, Godot.Collections.Array<GDictionary> rocks,
        Material material, PackedScene collision)
    {
        var baked = collision?.Instantiate<Node3D>();
        try
        {
            if (baked != null && baked.GetChildCount() != rocks.Count)
                throw new FormatException("The WATCH collision bake must match the number of surveyed rocks.");
            foreach (var rock in rocks)
                AddRock(parent, rock, material, baked);
        }
        finally { baked?.Free(); }
    }

    private static void AddRock(Node3D parent, GDictionary rock, Material material, Node3D baked)
    {
        string name = rock["name"].AsString();
        var mesh = rock.TryGetValue(ErodedRockMeshes.MeshKey, out var source)
            ? source.As<ArrayMesh>() : BuildLoft(rock["rings"].AsGodotArray<Vector3[]>());
        var body = baked == null ? CreateBody(mesh) : DetachBody(baked, name);
        var instance = new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = material, Transform = body.Transform };
        body.Transform = Transform3D.Identity;
        instance.AddChild(body);
        parent.AddChild(instance);
    }

    private static StaticBody3D DetachBody(Node3D baked, string name)
    {
        var body = baked.GetNodeOrNull<StaticBody3D>(name);
        if (body == null || body.GetChildCount() != 1 ||
            body.GetChild(0) is not CollisionShape3D { Shape: ConcavePolygonShape3D { BackfaceCollision: true } } collider)
            throw new FormatException($"The WATCH collision bake has no valid body for {name}.");
        collider.Owner = null;
        body.Owner = null;
        baked.RemoveChild(body);
        body.Name = nameof(StaticBody3D);
        return body;
    }

    private static StaticBody3D CreateBody(ArrayMesh mesh)
    {
        var shape = mesh.CreateTrimeshShape();
        shape.BackfaceCollision = true;
        var body = new StaticBody3D();
        body.AddChild(new CollisionShape3D { Shape = shape });
        return body;
    }

    private static ArrayMesh BuildLoft(Godot.Collections.Array<Vector3[]> rings)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 1; i < rings.Count; i++)
            AddSides(surface, rings[i - 1], rings[i]);
        AddCap(surface, rings[0], false);
        AddCap(surface, rings[^1], true);
        return surface.Commit();
    }

    private static void AddSides(SurfaceTool surface, Vector3[] lower, Vector3[] upper)
    {
        float orientation = Mathf.Sign(SignedArea(lower));
        for (int i = 0; i < lower.Length; i++)
        {
            int next = (i + 1) % lower.Length;
            Vector3 edge = lower[next] - lower[i];
            var outward = new Vector3(edge.Z, 0f, -edge.X) * orientation;
            Emit(surface, lower[i], lower[next], upper[next], outward);
            Emit(surface, lower[i], upper[next], upper[i], outward);
        }
    }

    private static float SignedArea(Vector3[] ring)
    {
        float area = 0f;
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            area += a.X * b.Z - a.Z * b.X;
        }
        return area * 0.5f;
    }

    private static void AddCap(SurfaceTool surface, Vector3[] ring, bool top)
    {
        var polygon = ring.Select(p => new Vector2(p.X, p.Z)).ToArray();
        var indices = Geometry2D.TriangulatePolygon(polygon);
        if (indices.Length == 0)
            throw new FormatException($"Could not triangulate geological cap at {ring[0]}.");
        var outward = top ? Vector3.Up : Vector3.Down;
        for (int i = 0; i < indices.Length; i += 3)
            Emit(surface, ring[indices[i]], ring[indices[i + 1]], ring[indices[i + 2]], outward);
    }

    private static void Emit(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < DegenerateAreaSquared) return;
        if (normal.Dot(outward) < 0)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        normal = normal.Normalized();
        foreach (var vertex in new[] { a, b, c })
        {
            surface.SetNormal(normal);
            surface.AddVertex(vertex);
        }
    }
}
