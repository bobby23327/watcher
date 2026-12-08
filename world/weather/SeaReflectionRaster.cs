using Godot;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class SeaReflectionRaster : IDisposable
{
    private const float CellMeters = 1f;
    private const int RegionCells = 128;
    private const int TileCells = 16;
    private const int TilesPerRegion = RegionCells / TileCells;
    private const int TileCoordinateBits = 3;
    private const int TileCoordinateMask = (1 << TileCoordinateBits) - 1;
    private const int RegionsPerGroup = 4;
    private const int TileSamples = TileCells * TileCells;
    private const int SurfaceBytes = RegionCells * RegionCells * sizeof(float);
    private const int PeakBytes = TilesPerRegion * TilesPerRegion * sizeof(float);
    private const int RetainedTiles = 512;
    private const int RetainedRegions = 64;
    private static readonly ArrayPool<float> TilePool = ArrayPool<float>.Create(TileSamples, RetainedTiles);
    private static readonly ArrayPool<byte> RegionPool = ArrayPool<byte>.Create(SurfaceBytes, RetainedRegions);
    private const float EmptyElevation = -65504f;
    private const float MinimumProjectedArea = 0.000001f;
    private static readonly StringName RegionCount = "sea_reflection_region_count";
    private static readonly StringName RegionTable = "sea_reflection_regions";
    private static readonly StringName AtlasBounds = "sea_reflection_atlas_bounds";
    private static readonly StringName AtlasPeak = "sea_reflection_max_height";
    private static readonly StringName Heights = "sea_reflection_surface";
    private static readonly StringName Peaks = "sea_reflection_heights";
    private static readonly StringName CellSize = "sea_reflection_cell_m";
    private readonly Dictionary<Vector2I, ElevationTiles> _regions = new();
    internal sealed record Region(Vector2 Origin, float Peak, int TileBounds, byte[] Surface, byte[] TilePeaks);

    private sealed class ElevationTiles : IDisposable
    {
        internal readonly float[][] Cells = new float[TilesPerRegion * TilesPerRegion][];

        internal void Record(Vector2I local, float height)
        {
            int tile = local.Y / TileCells * TilesPerRegion + local.X / TileCells;
            if (Cells[tile] == null)
            {
                Cells[tile] = TilePool.Rent(TileSamples);
                Cells[tile].AsSpan(0, TileSamples).Fill(EmptyElevation);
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
                    Cells[tile] = TilePool.Rent(TileSamples);
                    source.AsSpan(0, TileSamples).CopyTo(Cells[tile]);
                    continue;
                }
                for (int sample = 0; sample < TileSamples; sample++)
                    target[sample] = Mathf.Max(target[sample], source[sample]);
            }
        }

        public void Dispose()
        {
            foreach (var tile in Cells)
                if (tile != null) TilePool.Return(tile);
            Array.Clear(Cells);
        }
    }

    internal void Add(Vector3[] faces, Transform3D pose, float localDepthCutoff = float.NegativeInfinity,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (!pose.IsFinite()) throw new ArgumentException("Reflection geometry requires a finite transform.", nameof(pose));
        if (faces.Length % 3 != 0) throw new ArgumentException("Reflection geometry needs complete triangles.", nameof(faces));
        for (int i = 0; i < faces.Length; i += 3)
        {
            if (Mathf.Max(faces[i].Y, Mathf.Max(faces[i + 1].Y, faces[i + 2].Y)) <= localDepthCutoff) continue;
            cancellation.ThrowIfCancellationRequested();
            Rasterize(pose * faces[i], pose * faces[i + 1], pose * faces[i + 2], cancellation);
        }
    }

    private void Rasterize(Vector3 a, Vector3 b, Vector3 c, CancellationToken cancellation)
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
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = low.X; x < high.X; x++)
            {
                var offset = new Vector2(x + 0.5f, z + 0.5f) - start;
                float u = offset.Cross(ac) / area, v = ab.Cross(offset) / area;
                if (u < -margin.X || v < -margin.Y || u + v > 1f + margin.Z) continue;
                float height = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                Record(new Vector2I(x, z), Mathf.Clamp(height, minHeight, maxHeight));
            }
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
            regions[index++] = PackRegion((Vector2)region * (RegionCells * CellMeters), tiles,
                new byte[SurfaceBytes], new byte[PeakBytes]);
        return regions;
    }

    public void Dispose()
    {
        foreach (var tiles in _regions.Values) tiles.Dispose();
        _regions.Clear();
    }

    private static Region PackRegion(Vector2 origin, ElevationTiles tiles, byte[] surfaceBytes, byte[] peakBytes)
    {
        var surface = MemoryMarshal.Cast<byte, float>(surfaceBytes.AsSpan(0, SurfaceBytes));
        var peaks = MemoryMarshal.Cast<byte, float>(peakBytes.AsSpan(0, PeakBytes));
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
            foreach (float height in samples.AsSpan(0, TileSamples)) peaks[tile] = Mathf.Max(peaks[tile], height);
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

    internal sealed class Atlas
    {
        private sealed record Layer(List<ElevationTiles> Sources, Region Region);
        private readonly Dictionary<Vector2I, Layer> _layers;
        internal Region[] Regions { get; }

        private Atlas(Dictionary<Vector2I, Layer> layers, Region[] regions) => (_layers, Regions) = (layers, regions);

        internal static Atlas Build(List<Lazy<SeaReflectionRaster>> snapshots, Atlas previous, CancellationToken cancellation)
        {
            var inputs = CollectLayers(snapshots, cancellation);
            var layers = new Dictionary<Vector2I, Layer>(inputs.Count);
            var regions = new Region[inputs.Count];
            int index = 0;
            bool built = false;
            var atlas = new Atlas(layers, regions);
            try
            {
                var ordered = new List<KeyValuePair<Vector2I, List<ElevationTiles>>>(inputs);
                // Keep spatially adjacent regions in the same 4-region occlusion group so distant structures stay tight.
                ordered.Sort(static (a, b) => CompareRegionOrder(a.Key, b.Key));
                foreach (var (key, sources) in ordered)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Layer prior = null;
                    previous?._layers.TryGetValue(key, out prior);
                    var layer = PrepareLayer(key, sources, prior);
                    layers.Add(key, layer);
                    regions[index++] = layer.Region;
                }
                built = true;
                return atlas;
            }
            finally
            {
                if (!built) atlas.RecycleExcept(previous);
            }
        }

        private static int CompareRegionOrder(Vector2I a, Vector2I b)
        {
            const int Offset = 0x4000;
            uint codeA = MortonCode((uint)(a.X + Offset), (uint)(a.Y + Offset));
            uint codeB = MortonCode((uint)(b.X + Offset), (uint)(b.Y + Offset));
            int order = codeA.CompareTo(codeB);
            return order != 0 ? order : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y);
        }

        private static uint MortonCode(uint x, uint y)
        {
            static uint Spread(uint v)
            {
                v &= 0xFFFFu;
                v = (v | (v << 8)) & 0x00FF00FFu;
                v = (v | (v << 4)) & 0x0F0F0F0Fu;
                v = (v | (v << 2)) & 0x33333333u;
                return (v | (v << 1)) & 0x55555555u;
            }
            return Spread(x) | (Spread(y) << 1);
        }

        internal void RecycleExcept(Atlas retained)
        {
            foreach (var (key, layer) in _layers)
            {
                Layer keep = null;
                retained?._layers.TryGetValue(key, out keep);
                if (!ReferenceEquals(layer.Region.Surface, keep?.Region.Surface)) RegionPool.Return(layer.Region.Surface);
                if (!ReferenceEquals(layer.Region.TilePeaks, keep?.Region.TilePeaks)) RegionPool.Return(layer.Region.TilePeaks);
            }
        }

        private static Dictionary<Vector2I, List<ElevationTiles>> CollectLayers(
            List<Lazy<SeaReflectionRaster>> snapshots, CancellationToken cancellation)
        {
            var layers = new Dictionary<Vector2I, List<ElevationTiles>>();
            foreach (var snapshot in snapshots)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var (key, tiles) in snapshot.Value._regions)
                {
                    if (!layers.TryGetValue(key, out var sources)) layers.Add(key, sources = []);
                    sources.Add(tiles);
                }
            }
            return layers;
        }

        private static Layer PrepareLayer(Vector2I key, List<ElevationTiles> sources, Layer prior)
        {
            if (prior != null && SameSources(sources, prior.Sources)) return prior;
            using var merged = new ElevationTiles();
            foreach (var source in sources) merged.Merge(source);
            var region = PackRegion((Vector2)key * (RegionCells * CellMeters), merged,
                RegionPool.Rent(SurfaceBytes), RegionPool.Rent(PeakBytes));
            if (prior != null) region = ReuseLayerBytes(region, prior.Region);
            return new(sources, region);
        }

        private static bool SameSources(List<ElevationTiles> current, List<ElevationTiles> previous)
        {
            if (current.Count != previous.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (!ReferenceEquals(current[i], previous[i])) return false;
            return true;
        }

        private static Region ReuseLayerBytes(Region current, Region previous)
        {
            return current with
            {
                Surface = ReuseBytes(current.Surface, previous.Surface, SurfaceBytes),
                TilePeaks = ReuseBytes(current.TilePeaks, previous.TilePeaks, PeakBytes)
            };
        }

        private static byte[] ReuseBytes(byte[] current, byte[] previous, int length)
        {
            if (!current.AsSpan(0, length).SequenceEqual(previous.AsSpan(0, length))) return current;
            RegionPool.Return(current);
            return previous;
        }
    }

    internal sealed class AtlasBinding
    {
        private Region[] _published;
        private int _layerCapacity;
        private int _tableWidth;
        private Texture2DArray _surfaces, _peaks;
        private ImageTexture _table;

        internal void Bind(Region[] layers, ShaderMaterial[] materials)
        {
            bool sameSize = _published?.Length == layers.Length;
            bool sameTable = sameSize && TableMatches(layers);
            if (layers.Length > 0)
            {
                if (layers.Length <= _layerCapacity) UpdateLayers(layers);
                else CreateTextures(layers);
            }
            if (!sameTable) BindTable(layers, materials);
            _published = layers;
        }

        private void BindTable(Region[] layers, ShaderMaterial[] materials)
        {
            var bounds = Vector4.Zero;
            float peak = EmptyElevation;
            using var table = layers.Length > 0 ? CreateRegionTable(layers, out bounds, out peak) : null;
            if (table == null)
            {
                foreach (var material in materials) SetInputs(material, 0, bounds, peak, null, null, null);
                return;
            }
            int width = table.GetWidth();
            if (_tableWidth == width) _table.Update(table);
            else
            {
                _table = ImageTexture.CreateFromImage(table);
                _tableWidth = width;
            }
            foreach (var material in materials) SetInputs(material, layers.Length, bounds, peak, _table, _surfaces, _peaks);
        }

        private bool TableMatches(Region[] layers)
        {
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                var old = _published[i];
                if (layer.Origin != old.Origin || layer.Peak != old.Peak || layer.TileBounds != old.TileBounds) return false;
            }
            return true;
        }

        private void CreateTextures(Region[] layers)
        {
            var surfaces = new Godot.Collections.Array<Image>();
            var peaks = new Godot.Collections.Array<Image>();
            using var surfaceStorage = (Godot.Collections.Array)surfaces;
            using var peakStorage = (Godot.Collections.Array)peaks;
            foreach (var region in layers)
            {
                surfaces.Add(HeightImage(RegionCells, region.Surface));
                peaks.Add(HeightImage(TilesPerRegion, region.TilePeaks));
            }
            _surfaces = Upload(surfaces);
            _peaks = Upload(peaks);
            _layerCapacity = layers.Length;
        }

        private void UpdateLayers(Region[] layers)
        {
            for (int i = 0; i < layers.Length; i++)
            {
                var region = layers[i];
                var previous = _published != null && i < _published.Length ? _published[i] : null;
                if (!ReferenceEquals(region.Surface, previous?.Surface))
                {
                    using var image = HeightImage(RegionCells, region.Surface);
                    _surfaces.UpdateLayer(image, i);
                }
                if (!ReferenceEquals(region.TilePeaks, previous?.TilePeaks))
                {
                    using var image = HeightImage(TilesPerRegion, region.TilePeaks);
                    _peaks.UpdateLayer(image, i);
                }
            }
        }
    }

    private static Image CreateRegionTable(Region[] layers, out Vector4 atlasBounds, out float atlasPeak)
    {
        int groupCount = (layers.Length + RegionsPerGroup - 1) / RegionsPerGroup;
        int entries = layers.Length + (groupCount > 1 ? groupCount : 0);
        const int RegionTableRows = 2;
        var table = Image.CreateEmpty(entries, RegionTableRows, false, Image.Format.Rgbaf);
        var atlas = OccupiedBounds(layers[0]);
        atlasPeak = layers[0].Peak;
        for (int first = 0; first < layers.Length; first += RegionsPerGroup)
        {
            int end = Math.Min(layers.Length, first + RegionsPerGroup);
            var group = WriteRegionGroup(table, layers, first, end, out float groupPeak);
            atlas = atlas.Merge(group);
            atlasPeak = Mathf.Max(atlasPeak, groupPeak);
            if (groupCount == 1) continue;
            var bounds = GuardedBounds(group);
            int groupColumn = layers.Length + first / RegionsPerGroup;
            table.SetPixel(groupColumn, 0, new Color(bounds.X, bounds.Y, bounds.Z, bounds.W));
            table.SetPixel(groupColumn, 1, new Color(groupPeak, 0f, 0f));
        }
        atlasBounds = GuardedBounds(atlas);
        return table;
    }

    private static Rect2 WriteRegionGroup(Image table, Region[] layers, int first, int end, out float peak)
    {
        var bounds = OccupiedBounds(layers[first]);
        peak = layers[first].Peak;
        for (int layer = first; layer < end; layer++)
        {
            var region = layers[layer];
            table.SetPixel(layer, 0, new Color(region.Origin.X, region.Origin.Y, region.Peak, region.TileBounds));
            bounds = bounds.Merge(OccupiedBounds(region));
            peak = Mathf.Max(peak, region.Peak);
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
        Image.CreateFromData(size, size, false, Image.Format.Rf, heights.AsSpan(0, size * size * sizeof(float)));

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

    private static void SetInputs(ShaderMaterial material, int count, Vector4 bounds, float maxHeight, ImageTexture regions,
        Texture2DArray height, Texture2DArray peak)
    {
        material.SetShaderParameter(RegionTable, regions);
        material.SetShaderParameter(AtlasBounds, bounds);
        material.SetShaderParameter(AtlasPeak, maxHeight);
        material.SetShaderParameter(Heights, height);
        material.SetShaderParameter(Peaks, peak);
        material.SetShaderParameter(CellSize, CellMeters);
        material.SetShaderParameter(RegionCount, count);
    }
}
