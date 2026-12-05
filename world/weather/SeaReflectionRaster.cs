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
    private const int TileCoordinateBits = 3;
    private const int TileCoordinateMask = (1 << TileCoordinateBits) - 1;
    private const int RegionsPerGroup = 4;
    private const float EmptyElevation = -65504f;
    private const float MinimumProjectedArea = 0.000001f;
    private static readonly StringName RegionCount = "sea_reflection_region_count";
    private static readonly StringName RegionTable = "sea_reflection_regions";
    private static readonly StringName AtlasBounds = "sea_reflection_atlas_bounds";
    private static readonly StringName Heights = "sea_reflection_surface";
    private static readonly StringName Peaks = "sea_reflection_heights";
    private readonly Dictionary<Vector2I, ElevationTiles> _regions = new();
    internal sealed record Region(Vector2 Origin, float Peak, int TileBounds, byte[] Surface, byte[] TilePeaks);

    private sealed class ElevationTiles
    {
        internal readonly float[][] Cells = new float[TilesPerRegion * TilesPerRegion][];

        internal void Record(Vector2I local, float height)
        {
            int tile = local.Y / TileCells * TilesPerRegion + local.X / TileCells;
            if (Cells[tile] == null)
            {
                Cells[tile] = new float[TileCells * TileCells];
                Array.Fill(Cells[tile], EmptyElevation);
            }
            var samples = Cells[tile];
            int index = local.Y % TileCells * TileCells + local.X % TileCells;
            samples[index] = Mathf.Max(samples[index], height);
        }

        internal void Merge(ElevationTiles incoming)
        {
            for (int tile = 0; tile < Cells.Length; tile++)
            {
                if (incoming.Cells[tile] is not { } source) continue;
                if (Cells[tile] is not { } target)
                {
                    Cells[tile] = (float[])source.Clone();
                    continue;
                }
                for (int sample = 0; sample < target.Length; sample++)
                    target[sample] = Mathf.Max(target[sample], source[sample]);
            }
        }
    }

    internal void Add(Vector3[] faces, Transform3D pose, float localDepthCutoff = float.NegativeInfinity)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (!pose.IsFinite()) throw new ArgumentException("Reflection geometry requires a finite transform.", nameof(pose));
        if (faces.Length % 3 != 0) throw new ArgumentException("Reflection geometry needs complete triangles.", nameof(faces));
        for (int i = 0; i < faces.Length; i += 3)
        {
            if (Mathf.Max(faces[i].Y, Mathf.Max(faces[i + 1].Y, faces[i + 2].Y)) <= localDepthCutoff) continue;
            Rasterize(pose * faces[i], pose * faces[i + 1], pose * faces[i + 2]);
        }
    }

    internal void Merge(SeaReflectionRaster source)
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var (region, incoming) in source._regions)
            GetTiles(region).Merge(incoming);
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
        GetTiles(region).Record(cell - region * RegionCells, height);
    }

    private ElevationTiles GetTiles(Vector2I region)
    {
        if (!_regions.TryGetValue(region, out var tiles)) _regions.Add(region, tiles = new());
        return tiles;
    }

    internal Region[] PrepareRegions()
    {
        var regions = new Region[_regions.Count];
        int index = 0;
        foreach (var (region, tiles) in _regions)
            regions[index++] = PackRegion((Vector2)region * (RegionCells * CellMeters), tiles);
        return regions;
    }

    private static Region PackRegion(Vector2 origin, ElevationTiles tiles)
    {
        var surfaceBytes = new byte[RegionCells * RegionCells * sizeof(float)];
        var peakBytes = new byte[TilesPerRegion * TilesPerRegion * sizeof(float)];
        var surface = MemoryMarshal.Cast<byte, float>(surfaceBytes);
        var peaks = MemoryMarshal.Cast<byte, float>(peakBytes);
        surface.Fill(EmptyElevation);
        peaks.Fill(EmptyElevation);
        float highest = EmptyElevation;
        var low = Vector2I.One * (TilesPerRegion - 1);
        var high = Vector2I.Zero;
        for (int tile = 0; tile < peaks.Length; tile++)
        {
            if (tiles.Cells[tile] is not { } samples) continue;
            var coordinate = new Vector2I(tile % TilesPerRegion, tile / TilesPerRegion);
            low = low.Min(coordinate);
            high = high.Max(coordinate);
            CopyTile(samples, surface, tile);
            foreach (float height in samples) peaks[tile] = Mathf.Max(peaks[tile], height);
            highest = Mathf.Max(highest, peaks[tile]);
        }
        return new(origin, highest, PackTileBounds(low, high), surfaceBytes, peakBytes);
    }

    // The region table stores four 3-bit inclusive bounds in its spare float channel.
    private static int PackTileBounds(Vector2I low, Vector2I high) =>
        low.X | (low.Y << TileCoordinateBits) | (high.X << (2 * TileCoordinateBits)) | (high.Y << (3 * TileCoordinateBits));

    private static void CopyTile(ReadOnlySpan<float> samples, Span<float> surface, int tile)
    {
        int x = tile % TilesPerRegion * TileCells;
        int z = tile / TilesPerRegion * TileCells;
        for (int row = 0; row < TileCells; row++)
            samples.Slice(row * TileCells, TileCells).CopyTo(surface.Slice((z + row) * RegionCells + x, TileCells));
    }

    internal static void Bind(Region[] layers, ShaderMaterial[] materials)
    {
        if (layers.Length == 0)
        {
            foreach (var material in materials) SetInputs(material, 0, default, null, null, null);
            return;
        }
        using var regions = CreateRegionTable(layers, out var bounds);
        var surfaces = new Godot.Collections.Array<Image>();
        var peaks = new Godot.Collections.Array<Image>();
        foreach (var region in layers)
        {
            surfaces.Add(HeightImage(RegionCells, region.Surface));
            peaks.Add(HeightImage(TilesPerRegion, region.TilePeaks));
        }
        var surfaceTexture = Upload(surfaces);
        var peakTexture = Upload(peaks);
        var table = ImageTexture.CreateFromImage(regions);
        foreach (var material in materials) SetInputs(material, layers.Length, bounds, table, surfaceTexture, peakTexture);
    }

    private static Image CreateRegionTable(Region[] layers, out Vector4 atlasBounds)
    {
        int groupCount = (layers.Length + RegionsPerGroup - 1) / RegionsPerGroup;
        int entries = layers.Length + (groupCount > 1 ? groupCount : 0);
        var table = Image.CreateEmpty(entries, 1, false, Image.Format.Rgbaf);
        var atlas = OccupiedBounds(layers[0]);
        for (int first = 0; first < layers.Length; first += RegionsPerGroup)
        {
            int end = Math.Min(layers.Length, first + RegionsPerGroup);
            var group = WriteRegionGroup(table, layers, first, end);
            atlas = atlas.Merge(group);
            if (groupCount == 1) continue;
            var bounds = GuardedBounds(group);
            table.SetPixel(layers.Length + first / RegionsPerGroup, 0, new Color(bounds.X, bounds.Y, bounds.Z, bounds.W));
        }
        atlasBounds = GuardedBounds(atlas);
        return table;
    }

    private static Rect2 WriteRegionGroup(Image table, Region[] layers, int first, int end)
    {
        var bounds = OccupiedBounds(layers[first]);
        for (int layer = first; layer < end; layer++)
        {
            var region = layers[layer];
            table.SetPixel(layer, 0, new Color(region.Origin.X, region.Origin.Y, region.Peak, region.TileBounds));
            bounds = bounds.Merge(OccupiedBounds(region));
        }
        return bounds;
    }

    private static Rect2 OccupiedBounds(Region region)
    {
        const float tileMeters = TileCells * CellMeters;
        var low = TileCorner(region.TileBounds);
        var high = TileCorner(region.TileBounds >> (2 * TileCoordinateBits)) + Vector2I.One;
        return new Rect2(region.Origin + (Vector2)low * tileMeters, (Vector2)(high - low) * tileMeters);
    }

    private static Vector2I TileCorner(int bits) => new(bits & TileCoordinateMask, (bits >> TileCoordinateBits) & TileCoordinateMask);

    private static Vector4 GuardedBounds(Rect2 bounds)
    {
        // Group and region intersections subtract the origin in different float coordinate frames.
        var padded = bounds.Grow(CellMeters);
        return new(padded.Position.X, padded.Position.Y, padded.End.X, padded.End.Y);
    }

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

    private static void SetInputs(ShaderMaterial material, int count, Vector4 bounds, ImageTexture regions,
        Texture2DArray height, Texture2DArray peak)
    {
        material.SetShaderParameter(RegionTable, regions);
        material.SetShaderParameter(AtlasBounds, bounds);
        material.SetShaderParameter(Heights, height);
        material.SetShaderParameter(Peaks, peak);
        material.SetShaderParameter("sea_reflection_cell_m", CellMeters);
        material.SetShaderParameter(RegionCount, count);
    }
}
