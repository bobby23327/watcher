using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class BridgeDeckMesh
{
    private const Mesh.ArrayFormat SourceArrays = Mesh.ArrayFormat.FormatVertex | Mesh.ArrayFormat.FormatNormal |
        Mesh.ArrayFormat.FormatTangent | Mesh.ArrayFormat.FormatColor | Mesh.ArrayFormat.FormatIndex;
    private const int ArrayMask = (1 << (int)Mesh.ArrayType.Max) - 1;
    private const Mesh.ArrayFormat GrainFormat = (Mesh.ArrayFormat)((int)Mesh.ArrayCustomFormat.RgbFloat <<
        (int)Mesh.ArrayFormat.FormatCustom0Shift);
    private readonly List<Vector3> _vertices = [];
    private readonly List<Vector3> _normals = [];
    private readonly List<float> _tangents = [];
    private readonly List<Color> _colors = [];
    private readonly List<int> _indices = [];
    private readonly List<int> _bones = [];
    private readonly List<float> _weights = [];

    internal void Append(ArrayMesh part, int bone)
    {
        if ((part.SurfaceGetFormat(0) & (Mesh.ArrayFormat)ArrayMask & ~SourceArrays) != 0)
            throw new InvalidOperationException("Bridge deck batches need to preserve all source mesh channels.");
        using var arrays = part.SurfaceGetArrays(0);
        int offset = _vertices.Count;
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        _vertices.AddRange(points);
        _normals.AddRange(arrays[(int)Mesh.ArrayType.Normal].AsVector3Array());
        var tangents = arrays[(int)Mesh.ArrayType.Tangent];
        if (tangents.VariantType != Variant.Type.Nil) _tangents.AddRange(tangents.AsFloat32Array());
        _colors.AddRange(arrays[(int)Mesh.ArrayType.Color].AsColorArray());
        foreach (int index in arrays[(int)Mesh.ArrayType.Index].AsInt32Array())
            _indices.Add(offset + index);
        for (int i = 0; i < points.Length; i++)
        {
            _bones.Add(bone);
            _bones.Add(0);
            _bones.Add(0);
            _bones.Add(0);
            _weights.Add(1f);
            _weights.Add(0f);
            _weights.Add(0f);
            _weights.Add(0f);
        }
    }

    internal void Commit(ArrayMesh mesh, Material material, bool keepGrain)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var vertices = _vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        if (_tangents.Count > 0) arrays[(int)Mesh.ArrayType.Tangent] = _tangents.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
        arrays[(int)Mesh.ArrayType.Bones] = _bones.ToArray();
        arrays[(int)Mesh.ArrayType.Weights] = _weights.ToArray();
        // The wood shader evaluates grain on the unposed plank, including the carved bevels.
        if (keepGrain) arrays[(int)Mesh.ArrayType.Custom0] = MemoryMarshal.Cast<Vector3, float>(vertices.AsSpan()).ToArray();
        int surface = mesh.GetSurfaceCount();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: keepGrain ? GrainFormat : 0);
        if (mesh.GetSurfaceCount() != surface + 1)
            throw new InvalidOperationException("Bridge deck skin must produce one surface per material.");
        mesh.SurfaceSetMaterial(surface, material);
    }
}
