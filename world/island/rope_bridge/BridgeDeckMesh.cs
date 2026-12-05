using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MeshArrays = Godot.Collections.Array;

internal sealed class BridgeDeckMesh
{
    private const Mesh.ArrayFormat SourceArrays = Mesh.ArrayFormat.FormatVertex | Mesh.ArrayFormat.FormatNormal |
        Mesh.ArrayFormat.FormatColor | Mesh.ArrayFormat.FormatIndex;
    private const Mesh.ArrayFormat GrainFormat = (Mesh.ArrayFormat)((int)Mesh.ArrayCustomFormat.RgbFloat <<
        (int)Mesh.ArrayFormat.FormatCustom0Shift);
    private readonly List<Vector3> _vertices = [];
    private readonly List<Vector3> _normals = [];
    private readonly List<Color> _colors = [];
    private readonly List<int> _indices = [];
    private readonly List<int> _bones = [];
    private readonly List<float> _weights = [];

    internal Aabb Append(MeshArrays arrays, int bone)
    {
        RequireSourceChannels(arrays);
        int offset = _vertices.Count;
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        if (points.Length == 0) throw new InvalidOperationException("A bridge deck part needs vertices.");
        _vertices.AddRange(points);
        _normals.AddRange(arrays[(int)Mesh.ArrayType.Normal].AsVector3Array());
        _colors.AddRange(arrays[(int)Mesh.ArrayType.Color].AsColorArray());
        foreach (int index in arrays[(int)Mesh.ArrayType.Index].AsInt32Array())
            _indices.Add(offset + index);
        var bounds = new Aabb(points[0], Vector3.Zero);
        foreach (var point in points)
        {
            bounds = bounds.Expand(point);
            _bones.Add(bone);
            _bones.Add(0);
            _bones.Add(0);
            _bones.Add(0);
            _weights.Add(1f);
            _weights.Add(0f);
            _weights.Add(0f);
            _weights.Add(0f);
        }
        return bounds;
    }

    private static void RequireSourceChannels(MeshArrays arrays)
    {
        Mesh.ArrayFormat format = 0;
        for (int i = 0; i < arrays.Count; i++)
            if (arrays[i].VariantType != Variant.Type.Nil) format |= (Mesh.ArrayFormat)(1L << i);
        if (format != SourceArrays)
            throw new InvalidOperationException($"Unexpected source channels for a bridge deck part: {format}.");
    }

    internal void Commit(ArrayMesh mesh, Material material, bool keepGrain)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var vertices = _vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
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
