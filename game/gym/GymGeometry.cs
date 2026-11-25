using Godot;
using System;
using System.Collections.Generic;

internal enum GymFinish { Concrete, Chalk, Slate, Rail, Ochre, Teal }

internal sealed class GymGeometry
{
    private readonly StaticBody3D _body;
    private readonly Dictionary<GymFinish, SurfaceTool> _surfaces = new();
    private static readonly Color[] Palette =
    [
        new("aebbbb"), new("eae8d9"), new("58676a"), new("344449"), new("e9a03f"), new("50817d")
    ];

    internal GymGeometry(Node3D parent)
    {
        _body = new StaticBody3D { Name = "Course" };
        parent.AddChild(_body);
    }

    internal void Box(Vector3 center, Vector3 size, GymFinish finish)
        => Box(new Transform3D(Basis.Identity, center), size, finish);

    internal void Beam(Vector3 start, Vector3 end, float width, float height, GymFinish finish)
    {
        var axis = end - start;
        var up = Mathf.Abs(axis.Normalized().Dot(Vector3.Up)) > 0.99f ? Vector3.Right : Vector3.Up;
        var frame = Basis.LookingAt(axis, up);
        Box(new Transform3D(frame, (end + start) * 0.5f), new(width, height, axis.Length()), finish);
    }

    private void Box(Transform3D transform, Vector3 size, GymFinish finish)
    {
        Vector3 half = size * 0.5f;
        var top = new Vector3[] {
            transform * new Vector3(-half.X, half.Y, -half.Z), transform * new Vector3(-half.X, half.Y, half.Z),
            transform * new Vector3(half.X, half.Y, half.Z), transform * new Vector3(half.X, half.Y, -half.Z)
        };
        var down = transform.Basis * (Vector3.Down * size.Y);
        var bottom = Array.ConvertAll(top, vertex => vertex + down);
        DrawPrism(top, bottom, finish);
        _body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Transform = transform });
    }

    internal void Tread(Vector3[] top, float thickness, GymFinish finish)
    {
        var bottom = Array.ConvertAll(top, point => point + Vector3.Down * thickness);
        DrawPrism(top, bottom, finish);
        Vector3[] hull = [.. top, .. bottom];
        _body.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = hull } });
    }

    private void DrawPrism(Vector3[] top, Vector3[] bottom, GymFinish finish)
    {
        var center = (top[0] + top[1] + top[2] + top[3] + bottom[0] + bottom[1] + bottom[2] + bottom[3]) / 8;
        var surface = Surface(finish);
        Quad(surface, top[0], top[1], top[2], top[3], center);
        Quad(surface, bottom[0], bottom[1], bottom[2], bottom[3], center);
        for (int i = 0; i < top.Length; i++)
        {
            int next = (i + 1) % top.Length;
            Quad(surface, top[i], top[next], bottom[next], bottom[i], center);
        }
    }

    private static void Quad(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 center)
    {
        var normal = (c - a).Cross(b - a).Normalized();
        if (normal.Dot(a - center) < 0)
        {
            (b, d) = (d, b);
            normal = -normal;
        }
        foreach (var point in new[] { a, b, c, a, c, d })
        {
            surface.SetNormal(normal);
            surface.AddVertex(point);
        }
    }

    private SurfaceTool Surface(GymFinish finish)
    {
        if (_surfaces.TryGetValue(finish, out var existing)) return existing;
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(new StandardMaterial3D { AlbedoColor = Palette[(int)finish], Roughness = 0.86f });
        _surfaces.Add(finish, surface);
        return surface;
    }

    internal void Finish()
    {
        foreach (var (finish, surface) in _surfaces)
        {
            surface.Index();
            _body.AddChild(new MeshInstance3D { Name = finish.ToString(), Mesh = surface.Commit() });
            surface.Dispose();
        }
    }
}
