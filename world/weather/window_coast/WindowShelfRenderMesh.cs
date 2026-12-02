using Godot;
using System;
using System.Collections.Generic;

internal sealed class WindowShelfRenderMesh
{
    private const int PatchCells = 12;
    private const float DeepHeightErrorM = 0.35f, ShallowHeightErrorM = 0.025f;
    private const float DeepNormalError = 0.16f, ShallowNormalError = 0.08f, SandError = 0.04f;
    private const float DeepDetailDepthM = -5f, ShallowDetailDepthM = -1f;
    private const float FirstLodErrorMeters = 0.055f, LodErrorSpacing = 1.75f;
    private const float LodNormalMergeDegrees = 1f;
    private const int MaximumLodLevels = 2;
    private const int TriangleCorners = 3;

    private readonly record struct Patch(int X, int Z, int Cells);
    private readonly List<Patch> _patches = new();
    private readonly Vector3[] _vertices, _normals;
    private readonly Color[] _masks;
    private readonly bool[] _corners;
    private readonly int _side, _sectionCells;

    internal WindowShelfRenderMesh(Vector3[] vertices, Vector3[] normals, Color[] masks, int side, int sectionCells)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(normals);
        ArgumentNullException.ThrowIfNull(masks);
        ArgumentOutOfRangeException.ThrowIfLessThan(side, 2);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectionCells);
        if ((side - 1) % sectionCells != 0 || sectionCells % PatchCells != 0)
            throw new ArgumentException("Shelf sections must contain whole sediment patches.", nameof(sectionCells));
        int samples = checked(side * side);
        if (vertices.Length != samples || normals.Length != samples || masks.Length != samples)
            throw new ArgumentException("Every sediment sample requires a position, normal and color mask.");
        _vertices = vertices;
        _normals = normals;
        _masks = masks;
        _side = side;
        _sectionCells = sectionCells;
        _corners = new bool[vertices.Length];
        for (int z = 0; z < _side - 1; z += PatchCells)
        for (int x = 0; x < _side - 1; x += PatchCells)
            Refine(new Patch(x, z, PatchCells));
    }

    internal ArrayMesh BuildSection(int x, int z)
    {
        int sectionsPerSide = (_side - 1) / _sectionCells;
        if ((uint)x >= sectionsPerSide) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)z >= sectionsPerSide) throw new ArgumentOutOfRangeException(nameof(z));
        int startX = x * _sectionCells, startZ = z * _sectionCells;
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        var indices = new Dictionary<int, int>();
        foreach (var patch in _patches)
            if (patch.X >= startX && patch.X < startX + _sectionCells
                && patch.Z >= startZ && patch.Z < startZ + _sectionCells)
                EmitPatch(surface, indices, patch);
        using var arrays = surface.CommitToArrays();
        using var lods = BuildLods(arrays);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, lods: lods);
        return mesh;
    }

    private static Godot.Collections.Dictionary BuildLods(Godot.Collections.Array arrays)
    {
        using var simplifier = new ImporterMesh();
        using var skinTransforms = new Godot.Collections.Array();
        simplifier.AddSurface(Mesh.PrimitiveType.Triangles, arrays);
        simplifier.GenerateLods(LodNormalMergeDegrees, 0f, skinTransforms);
        var boundary = BoundaryEdges(arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        var lods = new Godot.Collections.Dictionary();
        float minimumError = FirstLodErrorMeters;
        for (int level = 0; level < simplifier.GetSurfaceLodCount(0) && lods.Count < MaximumLodLevels; level++)
        {
            var indices = simplifier.GetSurfaceLodIndices(0, level);
            // An edge removed from one section would open a gap against a finer neighbor.
            if (!boundary.SetEquals(BoundaryEdges(indices))) break;
            float error = Mathf.Max(minimumError, simplifier.GetSurfaceLodSize(0, level));
            lods.Add(error, indices);
            minimumError = error * LodErrorSpacing;
        }
        return lods;
    }

    private static HashSet<(int, int)> BoundaryEdges(int[] indices)
    {
        var edges = new HashSet<(int, int)>();
        for (int i = 0; i < indices.Length; i += TriangleCorners)
        {
            SetEdge(indices[i], indices[i + 1]);
            SetEdge(indices[i + 1], indices[i + 2]);
            SetEdge(indices[i + 2], indices[i]);
        }
        return edges;

        void SetEdge(int a, int b)
        {
            var edge = a < b ? (a, b) : (b, a);
            if (!edges.Add(edge)) edges.Remove(edge);
        }
    }

    private void Refine(Patch patch)
    {
        var (x, z, cells) = patch;
        if (cells == 1 || Fits(patch))
        {
            _patches.Add(patch);
            _corners[At(x, z)] = _corners[At(x + cells, z)] = true;
            _corners[At(x, z + cells)] = _corners[At(x + cells, z + cells)] = true;
            return;
        }
        int step = cells % 2 == 0 ? cells / 2 : 1;
        for (int dz = 0; dz < cells; dz += step)
        for (int dx = 0; dx < cells; dx += step)
            Refine(new Patch(x + dx, z + dz, step));
    }

    private bool Fits(Patch patch)
    {
        var (x, z, cells) = patch;
        int nw = At(x, z), ne = At(x + cells, z);
        int sw = At(x, z + cells), se = At(x + cells, z + cells);
        for (int dz = 0; dz <= cells; dz++)
        for (int dx = 0; dx <= cells; dx++)
        {
            float u = dx / (float)cells, v = dz / (float)cells;
            int sample = At(x + dx, z + dz);
            bool fits = dx + dz <= cells ? FitsTriangle(sample, nw, ne, sw, u, v)
                : FitsTriangle(sample, se, sw, ne, 1f - u, 1f - v);
            if (!fits) return false;
        }
        return true;
    }

    private bool FitsTriangle(int sample, int a, int b, int c, float u, float v)
    {
        float s = 1f - u - v;
        float depth = _vertices[sample].Y;
        float shallow = Mathf.SmoothStep(DeepDetailDepthM, ShallowDetailDepthM, depth);
        float height = s * _vertices[a].Y + u * _vertices[b].Y + v * _vertices[c].Y;
        if (Mathf.Abs(depth - height) > Mathf.Lerp(DeepHeightErrorM, ShallowHeightErrorM, shallow)) return false;
        var normal = s * _normals[a] + u * _normals[b] + v * _normals[c];
        float normalError = Mathf.Lerp(DeepNormalError, ShallowNormalError, shallow);
        if (normal.DistanceSquaredTo(_normals[sample]) > normalError * normalError) return false;
        float sand = s * _masks[a].R + u * _masks[b].R + v * _masks[c].R;
        return Mathf.Abs(sand - _masks[sample].R) <= SandError;
    }

    private void EmitPatch(SurfaceTool surface, Dictionary<int, int> indices, Patch patch)
    {
        var outline = Boundary(patch);
        if (outline.Count == 4)
        {
            Triangle(outline[0], outline[1], outline[3]);
            Triangle(outline[3], outline[1], outline[2]);
            return;
        }
        int center = At(patch.X + patch.Cells / 2, patch.Z + patch.Cells / 2);
        for (int i = 0; i < outline.Count; i++)
            Triangle(center, outline[i], outline[(i + 1) % outline.Count]);

        void Triangle(int a, int b, int c)
        {
            surface.AddIndex(SelectSample(surface, indices, a));
            surface.AddIndex(SelectSample(surface, indices, b));
            surface.AddIndex(SelectSample(surface, indices, c));
        }
    }

    private List<int> Boundary(Patch patch)
    {
        // Every patch, including across rendered section borders, shares its neighbors' edge samples.
        var outline = new List<int>();
        var (x, z, cells) = patch;
        for (int i = 0; i < cells; i++) Add(At(x + i, z));
        for (int i = 0; i < cells; i++) Add(At(x + cells, z + i));
        for (int i = 0; i < cells; i++) Add(At(x + cells - i, z + cells));
        for (int i = 0; i < cells; i++) Add(At(x, z + cells - i));
        return outline;

        void Add(int sample)
        {
            if (_corners[sample]) outline.Add(sample);
        }
    }

    private int SelectSample(SurfaceTool surface, Dictionary<int, int> indices, int sample)
    {
        if (indices.TryGetValue(sample, out int index)) return index;
        index = indices.Count;
        indices.Add(sample, index);
        surface.SetNormal(_normals[sample]);
        surface.SetColor(_masks[sample]);
        surface.AddVertex(_vertices[sample]);
        return index;
    }

    private int At(int x, int z) => z * _side + x;
}
