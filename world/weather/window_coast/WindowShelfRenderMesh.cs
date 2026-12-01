using Godot;
using System;
using System.Collections.Generic;

internal sealed class WindowShelfRenderMesh
{
    private const int PatchCells = 12;
    private const float DeepHeightErrorM = 0.35f, ShallowHeightErrorM = 0.025f;
    private const float DeepNormalError = 0.16f, ShallowNormalError = 0.08f, SandError = 0.04f;
    private const float DeepDetailDepthM = -5f, ShallowDetailDepthM = -1f;

    private readonly record struct Patch(int X, int Z, int Cells);
    private readonly List<Patch> _patches = new();
    private readonly Vector3[] _vertices, _normals;
    private readonly Color[] _masks;
    private readonly bool[] _corners;
    private readonly int _side, _sectionCells;

    internal WindowShelfRenderMesh(Vector3[] vertices, Vector3[] normals, Color[] masks, int side, int sectionCells)
    {
        if ((side - 1) % sectionCells != 0 || sectionCells % PatchCells != 0)
            throw new ArgumentException("Shelf sections must contain whole sediment patches.", nameof(sectionCells));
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
        int startX = x * _sectionCells, startZ = z * _sectionCells;
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        var indices = new Dictionary<int, int>();
        foreach (var patch in _patches)
            if (patch.X >= startX && patch.X < startX + _sectionCells
                && patch.Z >= startZ && patch.Z < startZ + _sectionCells)
                EmitPatch(surface, indices, patch);
        return surface.Commit();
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
