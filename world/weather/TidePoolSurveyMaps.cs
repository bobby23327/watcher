using Godot;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Watcher.Domain.Coast;

internal sealed class TidePoolSurveyMaps
{
    private static readonly StringName UCoastBoundsParameter = "u_CoastBounds";
    private static readonly StringName UBarrierMapParameter = "u_BarrierMap";
    private static readonly StringName UPitWaveSupportParameter = "u_PitWaveSupport";
    private static readonly StringName UTidalTerrainParameter = "u_TidalTerrain";
    private const int BarrierChannels = 2;
    private readonly ImageTexture _barriers, _terrain;
    private readonly byte[] _barrierPixels, _terrainPixels;
    private readonly float[] _basinSills;
    internal Rect2 Bounds { get; }
    internal Vector2I Size { get; }
    internal TidePoolSurvey Survey { get; }
    internal TidePoolWaveSupport WaveSupport { get; }

    internal TidePoolSurveyMaps(CoastSurveyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var grid = definition.TidalGrid ?? throw new ArgumentException("The coast requires a tidal grid.", nameof(definition));
        grid.Validate();
        Size = grid.Size;
        Bounds = grid.Bounds;
        var barriers = RequireMap(definition.TidalBarriers, Image.Format.Rgh, nameof(definition.TidalBarriers));
        var bed = RequireMap(definition.TidalTerrain, Image.Format.Rh, nameof(definition.TidalTerrain));
        _barrierPixels = barriers.GetData();
        _terrainPixels = bed.GetData();
        var atlas = MemoryMarshal.Cast<byte, Half>(_barrierPixels);
        var sill = ReadChannel(atlas, BarrierChannels, 0);
        var depth = ReadChannel(atlas, BarrierChannels, 1);
        var terrain = ReadChannel(MemoryMarshal.Cast<byte, Half>(_terrainPixels), 1, 0);
        Survey = new(terrain, sill, depth);
        _basinSills = sill.Where((_, i) => depth[i] > 0).Distinct().Order().ToArray();
        WaveSupport = new(grid, sill, depth);
        _barriers = ImageTexture.CreateFromImage(barriers);
        _terrain = ImageTexture.CreateFromImage(bed);
    }

    private Image RequireMap(Image image, Image.Format format, string name)
    {
        if (image == null || image.GetSize() != Size || image.GetFormat() != format || image.HasMipmaps())
            throw new ArgumentException($"{name} must be a baked {Size} {format} image without mipmaps.", name);
        return image;
    }

    private static float[] ReadChannel(ReadOnlySpan<Half> data, int channels, int channel)
    {
        var values = new float[data.Length / channels];
        for (int i = 0; i < values.Length; i++) values[i] = (float)data[i * channels + channel];
        return values;
    }

    internal void Bind(ShaderMaterial material)
    {
        var parameters = OceanShaderParameters.For(material);
        parameters.Set(UCoastBoundsParameter, new Vector4(Bounds.Position.X, Bounds.Position.Y, Bounds.Size.X, Bounds.Size.Y));
        parameters.Set(UBarrierMapParameter, _barriers);
        parameters.Set(UPitWaveSupportParameter, WaveSupport.Texture);
        parameters.Set(UTidalTerrainParameter, _terrain);
    }

    internal int ConnectedSills(float reach)
    {
        int index = Array.BinarySearch(_basinSills, reach);
        return index >= 0 ? index + 1 : ~index;
    }

    internal int CellIndex(Vector2I cell) => cell.Y * Size.X + cell.X;

    internal Vector2 BarrierAt(Vector2I cell)
    {
        if (cell.X < 0 || cell.Y < 0 || cell.X >= Size.X || cell.Y >= Size.Y) return Vector2.Zero;
        int i = CellIndex(cell) * BarrierChannels * sizeof(ushort);
        return new((float)BitConverter.ToHalf(_barrierPixels, i), (float)BitConverter.ToHalf(_barrierPixels, i + sizeof(ushort)));
    }

    internal float TerrainAtCell(Vector2I cell) => (float)BitConverter.ToHalf(_terrainPixels, CellIndex(cell) * sizeof(ushort));

    internal float TerrainAtGrid(Vector2 grid)
    {
        var last = Size - Vector2I.One;
        var centered = (grid - Vector2.One * 0.5f).Clamp(Vector2.Zero, last);
        var cell = (Vector2I)centered.Floor();
        var next = (cell + Vector2I.One).Min(last);
        var weight = centered - (Vector2)cell;
        float a = Mathf.Lerp(TerrainAtCell(cell), TerrainAtCell(new(next.X, cell.Y)), weight.X);
        float b = Mathf.Lerp(TerrainAtCell(new(cell.X, next.Y)), TerrainAtCell(next), weight.X);
        return Mathf.Lerp(a, b, weight.Y);
    }
}
