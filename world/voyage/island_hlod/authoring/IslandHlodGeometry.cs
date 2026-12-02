#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Array = Godot.Collections.Array;

internal readonly record struct IslandHlodVertex(Vector3 Position, Vector3 Normal, Color Albedo, Vector2 Finish);

internal readonly record struct IslandHlodGeometry(
    IslandHlodVertex[] Vertices, int[] Triangles, int[] SourceTriangles, float LodErrorMeters)
{
    private const int MinimumLodTriangles = 48;
    private const float MidErrorMeters = 0.13f;
    private const float FarErrorMeters = 0.95f;
    private const float BelowWaterCutoff = -5f;
    private const float LodNormalMergeDegrees = 28f;

    internal static float ErrorLimitMeters(IslandHlodTier tier) => tier switch
    {
        IslandHlodTier.Far => FarErrorMeters,
        IslandHlodTier.Mid => MidErrorMeters,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    internal static IslandHlodGeometry Capture(IslandHlodSurface surface, IslandHlodTier tier, IslandHlodPigments pigments)
    {
        var reference = CaptureSource(surface, pigments);
        if (surface.Part is IslandHlodPart.Reflection or IslandHlodPart.Marker ||
            reference.Triangles.Length < MinimumLodTriangles * 3)
            return reference;
        return Simplify(reference.Vertices, reference.Triangles, tier, surface.Part);
    }

    internal static IslandHlodGeometry CaptureSource(IslandHlodSurface surface, IslandHlodPigments pigments)
    {
        using var arrays = surface.Arrays;
        var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
        var texcoords = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        var detail = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
        var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        if (positions.Length == 0 || normals.Length != positions.Length)
            throw new InvalidDataException($"HLOD source {surface.Name} must have positions and normals.");
        if (indices.Length == 0) indices = Enumerable.Range(0, positions.Length).ToArray();
        if (indices.Length % 3 != 0) throw new InvalidDataException($"HLOD source {surface.Name} is not a triangle list.");
        var vertices = Transform(surface, pigments.Read(surface), positions, normals, colors, texcoords, detail);
        indices = TrimTriangles(vertices, indices, surface.Transform.Basis.Determinant() < 0f);
        return new(vertices, indices, indices, 0f);
    }

    private static IslandHlodGeometry Simplify(IslandHlodVertex[] vertices, int[] source, IslandHlodTier tier, IslandHlodPart part)
    {
        float limit = ErrorLimitMeters(tier);
        var measurement = IslandHlodError.Prepare(vertices, source);
        if (part == IslandHlodPart.Land)
        {
            var (clustered, indices) = IslandHlodClustering.Candidate(vertices, source, tier);
            if (indices.Length >= 3 && indices.Length < source.Length / 2)
            {
                float clusterError = measurement.Compare(clustered, indices);
                if (clusterError <= limit) return new(clustered, indices, source, clusterError);
            }
        }
        var (reduced, error) = Reduce(vertices, source, limit, measurement);
        return new(vertices, reduced, source, error);
    }

    private static IslandHlodVertex[] Transform(IslandHlodSurface source, IslandHlodPigment pigment,
        Vector3[] positions, Vector3[] normals, Color[] colors, Vector2[] uv, Vector2[] uv2)
    {
        var result = new IslandHlodVertex[positions.Length];
        var normalBasis = source.Transform.Basis.Inverse().Transposed();
        for (int index = 0; index < result.Length; index++)
        {
            Vector3 p = source.Transform * positions[index];
            Vector3 n = (normalBasis * normals[index]).Normalized();
            var sample = new IslandHlodSample(p, n, uv.Length > 0 ? uv[index] : Vector2.Zero,
                uv2.Length > 0 ? uv2[index] : Vector2.Zero, colors.Length > 0 ? colors[index] : Colors.White);
            var color = pigment.Sample(sample);
            result[index] = new IslandHlodVertex(p, n, new Color(color.R, color.G, color.B, 1f), pigment.Finish);
        }
        return result;
    }

    private static int[] TrimTriangles(IslandHlodVertex[] vertices, int[] indices, bool mirrored)
    {
        var visible = new List<int>(indices.Length);
        for (int start = 0; start < indices.Length; start += 3)
        {
            int a = indices[start];
            int b = indices[start + 1];
            int c = indices[start + 2];
            if (Math.Max(vertices[a].Position.Y, Math.Max(vertices[b].Position.Y, vertices[c].Position.Y)) < BelowWaterCutoff) continue;
            visible.Add(a);
            visible.Add(mirrored ? c : b);
            visible.Add(mirrored ? b : c);
        }
        return visible.ToArray();
    }

    private static (int[] Indices, float Error) Reduce(IslandHlodVertex[] vertices, int[] source, float maximumError,
        IslandHlodError.Measurement measurement)
    {
        using var importer = new ImporterMesh();
        using var data = Pack(vertices, source);
        using var boneTransforms = new Array();
        importer.AddSurface(Mesh.PrimitiveType.Triangles, data);
        importer.GenerateLods(LodNormalMergeDegrees, 0f, boneTransforms);
        int[] smallest = source;
        float selectedError = 0f;
        for (int lod = 0; lod < importer.GetSurfaceLodCount(0); lod++)
        {
            float error = importer.GetSurfaceLodSize(0, lod);
            if (error > maximumError) continue;
            int[] indices = importer.GetSurfaceLodIndices(0, lod);
            if (indices.Length < 3 || indices.Length >= smallest.Length) continue;
            error = measurement.Compare(vertices, indices);
            if (error > maximumError) continue;
            smallest = indices;
            selectedError = error;
        }
        return (smallest, selectedError);
    }

    internal static Array Pack(IEnumerable<IslandHlodVertex> vertices, int[] indices)
    {
        var packed = vertices as IslandHlodVertex[] ?? vertices.ToArray();
        var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = packed.Select(vertex => vertex.Position).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = packed.Select(vertex => vertex.Normal).ToArray();
        arrays[(int)Mesh.ArrayType.Color] = packed.Select(vertex => vertex.Albedo).ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = packed.Select(vertex => vertex.Finish).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices;
        return arrays;
    }
}
#endif
