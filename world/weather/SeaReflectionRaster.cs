using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class SeaReflectionRaster
{
    private const float CellMeters = 1f;
    private const int RegionCells = 128;
    private const int TileCells = 16;
    private const int TilesPerRegion = RegionCells / TileCells;
    private const float EmptyElevation = -65504f;
    private const float MinimumProjectedArea = 0.000001f;
    private static readonly StringName RegionCount = "sea_reflection_region_count";
    private static readonly StringName RegionTable = "sea_reflection_regions";
    private static readonly StringName Heights = "sea_reflection_surface";
    private static readonly StringName Peaks = "sea_reflection_heights";
    private readonly Dictionary<Vector2I, float[]> _regions = new();
    internal sealed record Region(Vector2 Origin, float Peak, byte[] Surface, byte[] TilePeaks);

    internal void Add(Vector3[] faces, Transform3D pose)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (!pose.IsFinite()) throw new ArgumentException("Reflection geometry requires a finite transform.", nameof(pose));
        if (faces.Length % 3 != 0) throw new ArgumentException("Reflection geometry needs complete triangles.", nameof(faces));
        for (int i = 0; i < faces.Length; i += 3)
            Rasterize(pose * faces[i], pose * faces[i + 1], pose * faces[i + 2]);
    }

    internal void Merge(SeaReflectionRaster source)
    {
        foreach (var (region, incoming) in source._regions)
        {
            if (!_regions.TryGetValue(region, out var elevations))
            {
                _regions.Add(region, (float[])incoming.Clone());
                continue;
            }
            for (int i = 0; i < elevations.Length; i++)
                elevations[i] = Mathf.Max(elevations[i], incoming[i]);
        }
    }

    private void Rasterize(Vector3 a, Vector3 b, Vector3 c)
    {
        var start = new Vector2(a.X, a.Z) / CellMeters;
        var end = new Vector2(b.X, b.Z) / CellMeters;
        var tip = new Vector2(c.X, c.Z) / CellMeters;
        var ab = end - start;
        var ac = tip - start;
        float area = ab.Cross(ac);
        if (Mathf.Abs(area) < MinimumProjectedArea) return;
        var low = (Vector2I)start.Min(end).Min(tip).Floor();
        var high = (Vector2I)start.Max(end).Max(tip).Ceil();
        float minHeight = Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y));
        float maxHeight = Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y));
        // A half-cell allowance admits sub-cell roof edges and narrow rock crowns.
        var margin = new Vector3(EdgePadding(ac), EdgePadding(ab), EdgePadding(ac - ab)) / Mathf.Abs(area);
        for (int z = low.Y; z < high.Y; z++)
        for (int x = low.X; x < high.X; x++)
        {
            var offset = new Vector2(x + 0.5f, z + 0.5f) - start;
            float u = offset.Cross(ac) / area, v = ab.Cross(offset) / area;
            if (u < -margin.X || v < -margin.Y || u + v > 1f + margin.Z) continue;
            float height = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
            Record(new Vector2I(x, z), Mathf.Clamp(height, minHeight, maxHeight));
        }
    }

    private static float EdgePadding(Vector2 edge) => 0.5f * (Mathf.Abs(edge.X) + Mathf.Abs(edge.Y));

    private void Record(Vector2I cell, float height)
    {
        var region = (Vector2I)(((Vector2)cell / RegionCells).Floor());
        if (!_regions.TryGetValue(region, out var elevations))
        {
            elevations = new float[RegionCells * RegionCells];
            Array.Fill(elevations, EmptyElevation);
            _regions.Add(region, elevations);
        }
        var local = cell - region * RegionCells;
        int index = local.Y * RegionCells + local.X;
        elevations[index] = Mathf.Max(elevations[index], height);
    }

    internal Region[] PrepareRegions()
    {
        var regions = new Region[_regions.Count];
        int index = 0;
        foreach (var (region, heights) in _regions)
        {
            var maximums = TileHeights(heights, out float highest);
            var origin = (Vector2)region * (RegionCells * CellMeters);
            regions[index++] = new(origin, highest, HeightBytes(heights), HeightBytes(maximums));
        }
        return regions;
    }

    internal static void Bind(Region[] layers, ShaderMaterial[] materials)
    {
        if (layers.Length == 0)
        {
            foreach (var material in materials) SetInputs(material, 0, null, null, null);
            return;
        }
        using var regions = Image.CreateEmpty(layers.Length, 1, false, Image.Format.Rgbaf);
        var surfaces = new Godot.Collections.Array<Image>();
        var peaks = new Godot.Collections.Array<Image>();
        int layer = 0;
        foreach (var (origin, highest, surface, tilePeaks) in layers)
        {
            regions.SetPixel(layer++, 0, new Color(origin.X, origin.Y, highest));
            surfaces.Add(HeightImage(RegionCells, surface));
            peaks.Add(HeightImage(TilesPerRegion, tilePeaks));
        }
        var surfaceTexture = Upload(surfaces);
        var peakTexture = Upload(peaks);
        var table = ImageTexture.CreateFromImage(regions);
        foreach (var material in materials) SetInputs(material, layer, table, surfaceTexture, peakTexture);
    }

    private static float[] TileHeights(float[] heights, out float highest)
    {
        var peaks = new float[TilesPerRegion * TilesPerRegion];
        Array.Fill(peaks, EmptyElevation);
        highest = EmptyElevation;
        for (int z = 0; z < RegionCells; z++)
        for (int x = 0; x < RegionCells; x++)
        {
            float height = heights[z * RegionCells + x];
            int tile = z / TileCells * TilesPerRegion + x / TileCells;
            peaks[tile] = Mathf.Max(peaks[tile], height);
            highest = Mathf.Max(highest, height);
        }
        return peaks;
    }

    private static byte[] HeightBytes(float[] heights) => MemoryMarshal.AsBytes(heights.AsSpan()).ToArray();

    private static Image HeightImage(int size, byte[] heights) =>
        Image.CreateFromData(size, size, false, Image.Format.Rf, heights);

    private static Texture2DArray Upload(Godot.Collections.Array<Image> images)
    {
        try
        {
            var texture = new Texture2DArray();
            var error = texture.CreateFromImages(images);
            if (error == Error.Ok) return texture;
            texture.Dispose();
            throw new InvalidOperationException($"Cannot upload sea reflection heights ({error}).");
        }
        finally
        {
            foreach (var image in images) image.Dispose();
        }
    }

    private static void SetInputs(ShaderMaterial material, int count, ImageTexture regions, Texture2DArray height, Texture2DArray peak)
    {
        material.SetShaderParameter(RegionTable, regions);
        material.SetShaderParameter(Heights, height);
        material.SetShaderParameter(Peaks, peak);
        material.SetShaderParameter("sea_reflection_cell_m", CellMeters);
        material.SetShaderParameter(RegionCount, count);
    }
}
