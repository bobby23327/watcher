using Godot;
using System;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

public partial class ReviewGeology : RefCounted
{
    private const float DegenerateAreaSquared = 0.000000001f;

    public void Build(Node3D parent, Godot.Collections.Array<GDictionary> rocks, Material material)
    {
        foreach (var rock in rocks)
        {
            var mesh = rock.TryGetValue(ErodedRockMeshes.MeshKey, out var baked)
                ? baked.As<ArrayMesh>() : BuildLoft(rock["rings"].AsGodotArray<Vector3[]>());
            var instance = new MeshInstance3D { Name = rock["name"].AsString(), Mesh = mesh, MaterialOverride = material };
            parent.AddChild(instance);
            var body = new StaticBody3D();
            instance.AddChild(body);
            var collision = mesh.CreateTrimeshShape();
            collision.BackfaceCollision = true;
            body.AddChild(new CollisionShape3D { Shape = collision });
        }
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
