#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Array = Godot.Collections.Array;

internal static class IslandHlodLegacyRelief
{
    private const string MainCliff = "BasaltIsland/ColumnarBasalt";
    private const string SatelliteCliff = "BasaltIsland/Satellite/ShatteredBasalt";
    private const string Archives = "res://world/voyage/legacy_watch/terrain/meshes/";
    private const string CoalescerPath = "res://world/voyage/island_hlod/authoring/legacy_wall_bands.gd";

    internal static bool TryAddCliff(IslandHlodSelection section, IslandHlodTier tier,
        IslandHlodBatches batches, IslandHlodPigments pigments)
    {
        string archivePath = section.Path switch
        {
            MainCliff => Archives + "basalt_columns.res",
            SatelliteCliff => Archives + "satellite_columns.res",
            _ => null,
        };
        if (archivePath == null) return false;
        var (vertices, indices, material) = ReadReference(section, pigments);
        float limit = IslandHlodGeometry.ErrorLimitMeters(tier);
        var candidate = CoalesceArchive(section, archivePath, material, pigments, limit * 0.8f);
        var reference = IslandHlodError.Prepare(vertices, indices);
        float error = reference.Compare(candidate.Vertices, candidate.Triangles);
        if (error > limit)
        {
            candidate = CoalesceArchive(section, archivePath, material, pigments, limit * 0.4f);
            error = reference.Compare(candidate.Vertices, candidate.Triangles);
        }
        bool accepted = error <= limit && candidate.Triangles.Length < indices.Length;
        GD.Print(FormattableString.Invariant($"LEGACY {tier} {section.Path}: {candidate.Triangles.Length / 3}/{indices.Length / 3} triangles, {error:F5} m sampled relief deviation, accepted={accepted}."));
        if (accepted)
            batches.Add(section.Part, candidate with { SourceTriangles = indices, LodErrorMeters = error });
        return accepted;
    }

    private static (IslandHlodVertex[], int[], Material) ReadReference(IslandHlodSelection section, IslandHlodPigments pigments)
    {
        var vertices = new List<IslandHlodVertex>();
        var indices = new List<int>();
        Material material = null;
        foreach (var surface in IslandHlodMeshSource.Read(section))
        {
            material ??= surface.Material;
            var geometry = IslandHlodGeometry.CaptureSource(surface, pigments);
            int start = vertices.Count;
            indices.AddRange(geometry.Triangles.Select(index => start + index));
            vertices.AddRange(geometry.Vertices);
        }
        return (vertices.ToArray(), indices.ToArray(), material);
    }

    private static IslandHlodGeometry CoalesceArchive(IslandHlodSelection section, string path, Material material,
        IslandHlodPigments pigments, float maximumError)
    {
        using var archive = GD.Load<ArrayMesh>(path) ?? throw new FileNotFoundException("Missing LEGACY cliff archive.", path);
        if (archive.GetSurfaceCount() != 1 || archive.SurfaceGetPrimitiveType(0) != Mesh.PrimitiveType.Triangles)
            throw new InvalidDataException($"Expected one triangle surface in {path}.");
        using var arrays = archive.SurfaceGetArrays(0);
        arrays[(int)Mesh.ArrayType.Index] = CoalescedIndices(arrays, path, maximumError);
        var source = new IslandHlodSurface(section.Path, section.Part, IslandHlodMeshSource.IslandTransform(section.Node),
            arrays.Duplicate(), material);
        return IslandHlodGeometry.CaptureSource(source, pigments);
    }

    private static int[] CoalescedIndices(Array arrays, string path, float maximumError)
    {
        using var script = GD.Load<GDScript>(CoalescerPath) ?? throw new FileNotFoundException("Missing cliff wall coalescer.", CoalescerPath);
        using var value = script.New(arrays[(int)Mesh.ArrayType.Vertex], arrays[(int)Mesh.ArrayType.Index]);
        using var coalescer = value.AsGodotObject() as RefCounted
            ?? throw new InvalidDataException($"Could not initialize the LEGACY cliff coalescer for {path}.");
        using var result = coalescer.Call("coalesced_exterior_indices", maximumError);
        if (result.VariantType != Variant.Type.PackedInt32Array)
            throw new InvalidDataException($"The coalescer returned invalid wall indices for {path}.");
        var indices = result.AsInt32Array();
        if (indices.Length == 0)
            throw new InvalidDataException($"The coalescer returned no retained wall profiles for {path}.");
        return indices;
    }
}
#endif
