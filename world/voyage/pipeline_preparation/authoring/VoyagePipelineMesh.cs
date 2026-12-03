#if TOOLS
using Godot;
using System.IO;
using MeshArrays = Godot.Collections.Array;

internal static class VoyagePipelineMesh
{
    internal readonly record struct Layout(Mesh.PrimitiveType Primitive, Mesh.ArrayFormat Format);

    private const int VertexCount = 3;
    private const int WeightsPerVertex = 4;
    private const Mesh.ArrayFormat VertexLayoutFlags =
        (Mesh.ArrayFormat)((1UL << (int)Mesh.ArrayFormat.CompressFlagsBase) - 1) |
        Mesh.ArrayFormat.FlagUse2DVertices | Mesh.ArrayFormat.FlagCompressAttributes | Mesh.ArrayFormat.FlagUse8BoneWeights;
    private static readonly Vector3[] Vertices = [new(-0.55f, 0.2f, 0.42f), new(0.42f, 0.9f, 0.22f), new(0.55f, 0.2f, -0.49f)];
    private static readonly Vector3 Normal = (Vertices[2] - Vertices[0]).Cross(Vertices[1] - Vertices[0]).Normalized();
    private static readonly Vector3 Tangent = (Vertices[2] - Vertices[0]).Normalized();
    private static readonly Vector2[] UV = [new(0.2f, 0.2f), new(0.5f, 0.8f), new(0.8f, 0.2f)];

    internal static Layout ReadLayout(Mesh mesh, int surface)
    {
        using var data = RenderingServer.MeshGetSurface(mesh.GetRid(), surface);
        var format = (Mesh.ArrayFormat)data["format"].AsInt64() & VertexLayoutFlags;
        var primitive = (Mesh.PrimitiveType)data["primitive"].AsInt32();
        if (primitive != Mesh.PrimitiveType.Triangles || !format.HasFlag(Mesh.ArrayFormat.FormatVertex) ||
            format.HasFlag(Mesh.ArrayFormat.FlagUse2DVertices) || mesh is ArrayMesh array && array.GetBlendShapeCount() > 0)
            throw new InvalidDataException($"Unsupported voyage vertex layout {primitive}/{format} in {mesh.ResourcePath}:{surface}.");
        return new(primitive, format);
    }

    internal static ArrayMesh Create(Layout layout, Material material = null)
    {
        var format = layout.Format;
        using var arrays = new MeshArrays();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Vertices;
        if (format.HasFlag(Mesh.ArrayFormat.FormatNormal))
            arrays[(int)Mesh.ArrayType.Normal] = new[] { Normal, Normal, Normal };
        if (format.HasFlag(Mesh.ArrayFormat.FormatTangent)) arrays[(int)Mesh.ArrayType.Tangent] = Tangents();
        if (format.HasFlag(Mesh.ArrayFormat.FormatColor))
            arrays[(int)Mesh.ArrayType.Color] = new[] { Colors.White, Colors.White, Colors.White };
        if (format.HasFlag(Mesh.ArrayFormat.FormatTexUV)) arrays[(int)Mesh.ArrayType.TexUV] = UV;
        if (format.HasFlag(Mesh.ArrayFormat.FormatTexUV2)) arrays[(int)Mesh.ArrayType.TexUV2] = UV;
        if (format.HasFlag(Mesh.ArrayFormat.FormatIndex)) arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2 };
        AddCustomData(arrays, format);
        AddSkin(arrays, format);
        var sample = new ArrayMesh();
        sample.AddSurfaceFromArrays(layout.Primitive, arrays, flags: format);
        if (sample.GetSurfaceCount() != 1)
            throw new InvalidDataException($"Cannot create a sample for voyage vertex layout {format}.");
        var actual = ReadLayout(sample, 0);
        if (actual != layout)
            throw new InvalidDataException($"Cannot reproduce voyage vertex layout {format}, generated {actual.Format}.");
        sample.SurfaceSetMaterial(0, material);
        return sample;
    }

    private static float[] Tangents() =>
    [
        Tangent.X, Tangent.Y, Tangent.Z, 1f, Tangent.X, Tangent.Y, Tangent.Z, 1f, Tangent.X, Tangent.Y, Tangent.Z, 1f
    ];

    private static void AddCustomData(MeshArrays arrays, Mesh.ArrayFormat format)
    {
        for (int channel = (int)Mesh.ArrayType.Custom0; channel <= (int)Mesh.ArrayType.Custom3; channel++)
        {
            if (!format.HasFlag((Mesh.ArrayFormat)(1UL << channel))) continue;
            int index = channel - (int)Mesh.ArrayType.Custom0;
            int shift = (int)Mesh.ArrayFormat.FormatCustom0Shift + index * (int)Mesh.ArrayFormat.FormatCustomBits;
            var encoding = (Mesh.ArrayCustomFormat)(((ulong)format >> shift) & (ulong)Mesh.ArrayFormat.FormatCustomMask);
            arrays[channel] = encoding switch
            {
                Mesh.ArrayCustomFormat.Rgba8Unorm or Mesh.ArrayCustomFormat.Rgba8Snorm or Mesh.ArrayCustomFormat.RgHalf
                    => Variant.From(new byte[VertexCount * 4]),
                Mesh.ArrayCustomFormat.RgbaHalf => Variant.From(new byte[VertexCount * 8]),
                _ => Variant.From(new float[VertexCount * (1 + (int)encoding - (int)Mesh.ArrayCustomFormat.RFloat)])
            };
        }
    }

    private static void AddSkin(MeshArrays arrays, Mesh.ArrayFormat format)
    {
        if (!format.HasFlag(Mesh.ArrayFormat.FormatBones)) return;
        int influences = format.HasFlag(Mesh.ArrayFormat.FlagUse8BoneWeights) ? 2 * WeightsPerVertex : WeightsPerVertex;
        arrays[(int)Mesh.ArrayType.Bones] = new int[VertexCount * influences];
        if (!format.HasFlag(Mesh.ArrayFormat.FormatWeights)) return;
        var weights = new float[VertexCount * influences];
        for (int vertex = 0; vertex < VertexCount; vertex++) weights[vertex * influences] = 1f;
        arrays[(int)Mesh.ArrayType.Weights] = weights;
    }
}
#endif
