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
        var layout = SurfaceLayout(mesh, surface);
        var (primitive, format) = layout;
        if (primitive != Mesh.PrimitiveType.Triangles || !format.HasFlag(Mesh.ArrayFormat.FormatVertex) ||
            format.HasFlag(Mesh.ArrayFormat.FlagUse2DVertices) || mesh is ArrayMesh array && array.GetBlendShapeCount() > 0)
            throw new InvalidDataException($"Unsupported voyage vertex layout {primitive}/{format} in {mesh.ResourcePath}:{surface}.");
        return layout;
    }

    internal static ArrayMesh Create(Layout layout)
    {
        var sample = new ArrayMesh();
        AddSampleSurface(sample, layout);
        return sample;
    }

    internal static ArrayMesh CreateProbeSlice(Mesh original, int start, int count)
    {
        // The isolated viewport needs the same pipeline inputs. ArrayMesh exposes their format without geometry readback.
        var sample = SliceGeometry(original, start, count);
        if (original is ArrayMesh { ShadowMesh: { } shadow } && shadow.GetSurfaceCount() == original.GetSurfaceCount())
            sample.ShadowMesh = SliceGeometry(shadow, start, count);
        return sample;
    }

    private static ArrayMesh SliceGeometry(Mesh original, int start, int count)
    {
        var sample = new ArrayMesh { CustomAabb = original.GetAabb() };
        if (original is ArrayMesh array)
        {
            sample.BlendShapeMode = array.BlendShapeMode;
            for (int i = 0; i < array.GetBlendShapeCount(); i++) sample.AddBlendShape(array.GetBlendShapeName(i));
        }
        for (int i = 0; i < count; i++)
        {
            int surface = start + i;
            AddSampleSurface(sample, SurfaceLayout(original, surface));
            sample.SurfaceSetMaterial(i, original.SurfaceGetMaterial(surface));
        }
        return sample;
    }

    private static Layout SurfaceLayout(Mesh mesh, int surface)
    {
        if (mesh is ArrayMesh array)
            return new(array.SurfaceGetPrimitiveType(surface), array.SurfaceGetFormat(surface) & VertexLayoutFlags);
        using var data = RenderingServer.MeshGetSurface(mesh.GetRid(), surface);
        return new((Mesh.PrimitiveType)data["primitive"].AsInt32(), (Mesh.ArrayFormat)data["format"].AsInt64() & VertexLayoutFlags);
    }

    private static void AddSampleSurface(ArrayMesh sample, Layout layout)
    {
        var format = layout.Format;
        using var arrays = new MeshArrays();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = format.HasFlag(Mesh.ArrayFormat.FlagUse2DVertices) ? Variant.From(UV) : Variant.From(Vertices);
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
        using var shape = new MeshArrays();
        shape.Resize((int)Mesh.ArrayType.Max);
        for (int channel = (int)Mesh.ArrayType.Vertex; channel <= (int)Mesh.ArrayType.Tangent; channel++)
            shape[channel] = arrays[channel];
        var shapes = new Godot.Collections.Array<MeshArrays>();
        using var nativeShapes = (MeshArrays)shapes;
        for (int i = 0; i < sample.GetBlendShapeCount(); i++) shapes.Add(shape);
        int index = sample.GetSurfaceCount();
        sample.AddSurfaceFromArrays(layout.Primitive, arrays, shapes, flags: format);
        if (sample.GetSurfaceCount() != index + 1) throw new InvalidDataException($"Cannot sample voyage vertex layout {format}.");
        var actual = SurfaceLayout(sample, index);
        if (actual != layout)
            throw new InvalidDataException($"Cannot reproduce voyage vertex layout {format}, generated {actual.Format}.");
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
