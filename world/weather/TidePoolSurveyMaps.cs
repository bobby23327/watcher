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
        var atlas = MemoryMarshal.Cast<byte, Half>(barriers.GetData());
        var sill = ReadChannel(atlas, BarrierChannels, 0);
        var depth = ReadChannel(atlas, BarrierChannels, 1);
        var terrain = ReadChannel(MemoryMarshal.Cast<byte, Half>(bed.GetData()), 1, 0);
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
}
