using Godot;
using System;
using System.Collections.Generic;

public partial class MeshBuilder : RefCounted
{
    public enum VertexData
    {
        Rigid,
        WindWeighted,
    }

    public const int TubeSides = 7;
    private SurfaceTool _surface = new SurfaceTool();
    private VertexData _vertexData;

    public MeshBuilder(VertexData vertexData = VertexData.Rigid)
    {
        _vertexData = vertexData;
        _surface.Begin(Mesh.PrimitiveType.Triangles);
    }

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color tint, Vector3 weights = default)
    {
        var normal = (b - a).Cross(c - a);
        if (normal.LengthSquared() < 1e-10f)
            return;
        normal = normal.Normalized();
        AddPoint(a, normal, tint, weights.X);
        AddPoint(c, normal, tint, weights.Z);
        AddPoint(b, normal, tint, weights.Y);
    }

    public void AddPoint(Vector3 point, Vector3 normal, Color tint, float flexibility)
    {
        if (_vertexData == VertexData.WindWeighted)
        {
            _surface.SetUV2(new Vector2(flexibility, 0.0f));
        }
        _surface.SetNormal(normal);
        _surface.SetColor(tint);
        _surface.AddVertex(point);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint, Vector4 weights = default)
    {
        Triangle(a, b, c, tint, new Vector3(weights.X, weights.Y, weights.Z));
        Triangle(a, c, d, tint, new Vector3(weights.X, weights.Z, weights.W));
    }

    public void Tube(Vector3 a, Vector3 b, float radius, Color tint, int sides = TubeSides, Vector2 flex = default)
    {
        if (!(radius > 0 && sides >= 3))
            throw new ArgumentException("A tube needs a positive radius and at least three sides.");
        var axis = (b - a).Normalized();
        if (!(axis.LengthSquared() > 0.99f))
            throw new ArgumentException("Tube endpoints must define a nonzero axis.");
        var reference = Mathf.Abs(axis.Y) > 0.8f ? Vector3.Right : Vector3.Up;
        var across = axis.Cross(reference).Normalized() * radius;
        var along = axis.Cross(across);
        var rim = new List<Vector3>();
        for (int i = 0; i < sides; i++)
        {
            var angle = Mathf.Tau * i / sides;
            rim.Add(across * Mathf.Cos(angle) + along * Mathf.Sin(angle));
        }
        var sideWeights = new Vector4(flex.X, flex.X, flex.Y, flex.Y);
        for (int i = 0; i < sides; i++)
        {
            var j = (i + 1) % sides;
            Quad(a + rim[i], a + rim[j], b + rim[j], b + rim[i], tint, sideWeights);
            Triangle(b, b + rim[i], b + rim[j], tint, Vector3.One * flex.Y);
            Triangle(a, a + rim[j], a + rim[i], tint, Vector3.One * flex.X);
        }
    }

    public ArrayMesh Commit()
    {
        _surface.Index();
        var result = _surface.Commit();
        if (!(result != null && result.GetSurfaceCount() == 1))
            throw new InvalidOperationException("Committing the surface must produce a single-surface mesh.");
        return result;
    }
}
