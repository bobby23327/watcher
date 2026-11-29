using Godot;
using System;
using System.Collections.Generic;

internal enum IceForm { Pan, Slab, Ridge }

internal sealed record IceModel(Mesh Mesh, Vector3[] Hull);

internal sealed class SeaPhenomenonMeshes
{
    private readonly IceModel[] _ice = new IceModel[3];
    private readonly (Mesh Body, Mesh Head)[] _seals = new (Mesh, Mesh)[3];
    private readonly StandardMaterial3D _icePaint = Pigment(0.64f);
    private readonly StandardMaterial3D _wetSkin = Pigment(0.42f);
    private Mesh _whale;

    internal IceModel Ice(IceForm form) => _ice[(int)form] ??= SeaIceMesh.Build(form, _icePaint);
    internal Mesh Whale => _whale ??= SeaAnimalMesh.Whale(_wetSkin);

    internal (Mesh Body, Mesh Head) Seal(int coat)
    {
        if (_seals[coat].Body == null) _seals[coat] = SeaAnimalMesh.Seal(coat, _wetSkin);
        return _seals[coat];
    }

    internal static ShaderMaterial Material(string shaderName)
    {
        string path = $"res://game/voyage/offshore/phenomena/{shaderName}.gdshader";
        var shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing {path}.");
        return new ShaderMaterial { Shader = shader };
    }

    private static StandardMaterial3D Pigment(float roughness) => new()
    {
        VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = roughness
    };

    internal static MeshInstance3D Model(string name, Mesh mesh) => new()
    {
        Name = name, Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
    };
}

internal sealed class SeaMeshFaces
{
    private readonly List<Vector3> _position = new();
    private readonly List<Vector3> _normal = new();
    private readonly List<Color> _pigment = new();

    internal void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color pigment)
    {
        Vector3 normal = (c - a).Cross(b - a).Normalized();
        if (normal.Dot(outward) < 0f)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        _position.Add(a);
        _position.Add(b);
        _position.Add(c);
        for (int vertex = 0; vertex < 3; vertex++)
        {
            _normal.Add(normal);
            _pigment.Add(pigment);
        }
    }

    internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color pigment)
    {
        Triangle(a, b, c, outward, pigment);
        Triangle(a, c, d, outward, pigment);
    }

    internal void Fin(Vector3 root, Vector3 tip, Vector3 trailing, float thickness, Color pigment)
    {
        Vector3 middle = (root + tip + trailing) / 3f + Vector3.Up * thickness;
        Triangle(root, tip, middle, Vector3.Up, pigment);
        Triangle(tip, trailing, middle, Vector3.Up, pigment.Darkened(0.10f));
        Triangle(trailing, root, middle, Vector3.Up, pigment.Lightened(0.05f));
        Triangle(root, tip, trailing, Vector3.Down, pigment.Darkened(0.17f));
    }

    internal Mesh Finish(Material material)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _position.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normal.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _pigment.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }
}
