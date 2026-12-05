#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal readonly record struct IslandHlodCell(IslandHlodPart Part, Vector2I Index)
{
    internal string Label => Part == IslandHlodPart.Marker ? "PassiveLamp" : $"{Part}_{Index.X}_{Index.Y}";
}

internal enum IslandHlodStructureGrouping { ByPart, Combined, CombinedExceptTower }

internal sealed class IslandHlodBatches(float cellMeters, IslandHlodStructureGrouping structures)
{
    private readonly Dictionary<IslandHlodCell, IslandHlodBatch> _cells = [];

    internal int InputTriangles { get; private set; }
    internal float LodErrorMeters { get; private set; }
    internal float FeatureErrorMeters { get; private set; }
    internal IEnumerable<KeyValuePair<IslandHlodCell, IslandHlodBatch>> Ordered =>
        _cells.OrderBy(cell => cell.Key.Part).ThenBy(cell => cell.Key.Index.X).ThenBy(cell => cell.Key.Index.Y);

    internal void Add(IslandHlodPart part, IslandHlodGeometry geometry)
    {
        var vertices = geometry.Vertices;
        var triangles = geometry.Triangles;
        for (int start = 0; start < triangles.Length; start += 3)
        {
            var center = (vertices[triangles[start]].Position + vertices[triangles[start + 1]].Position
                + vertices[triangles[start + 2]].Position) / 3f;
            var cell = Cell(part, center);
            if (!_cells.TryGetValue(cell, out var batch))
                _cells.Add(cell, batch = new IslandHlodBatch());
            batch.Add(vertices, triangles.AsSpan(start, 3));
        }
        if (part is IslandHlodPart.Marker or IslandHlodPart.Reflection) return;
        InputTriangles += geometry.SourceTriangles.Length / 3;
        LodErrorMeters = Math.Max(LodErrorMeters, geometry.LodErrorMeters);
    }

    internal void RecordOmittedFender(IslandHlodSurface surface)
    {
        using var arrays = surface.Arrays;
        var heights = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()
            .Select(position => (surface.Transform * position).Y).ToArray();
        const float MeanWaterline = 0f;
        FeatureErrorMeters = Math.Max(FeatureErrorMeters, heights.Max() - Math.Max(MeanWaterline, heights.Min()));
    }

    private IslandHlodCell Cell(IslandHlodPart part, Vector3 position)
    {
        if (part is IslandHlodPart.Reflection or IslandHlodPart.Marker) return new(part, Vector2I.Zero);
        if (part != IslandHlodPart.Land && structures != IslandHlodStructureGrouping.ByPart
            && !(structures == IslandHlodStructureGrouping.CombinedExceptTower && part == IslandHlodPart.Tower))
            part = IslandHlodPart.Structures;
        return new(part, new Vector2I(Mathf.FloorToInt(position.X / cellMeters), Mathf.FloorToInt(position.Z / cellMeters)));
    }
}

internal sealed class IslandHlodBatch
{
    private readonly List<IslandHlodVertex> _vertices = [];
    private readonly List<int> _indices = [];
    private readonly Dictionary<IslandHlodVertex, int> _remap = [];

    internal void Add(IslandHlodVertex[] vertices, Span<int> triangle)
    {
        foreach (int vertex in triangle)
        {
            var sample = vertices[vertex];
            if (!_remap.TryGetValue(sample, out int mapped))
            {
                mapped = _vertices.Count;
                _remap.Add(sample, mapped);
                _vertices.Add(sample);
            }
            _indices.Add(mapped);
        }
    }

    internal ArrayMesh CreateMesh()
    {
        using var arrays = IslandHlodGeometry.Pack(_vertices, _indices.ToArray());
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        if (mesh.GetSurfaceCount() != 1) throw new InvalidDataException("An HLOD batch must produce one surface.");
        return mesh;
    }
}
#endif
