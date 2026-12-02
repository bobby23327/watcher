using Godot;
using System;
using System.Runtime.InteropServices;

public sealed class CoastalBathymetry
{
    public const float MinDepthM = -2.0f;
    public const float OffshoreDepthM = 48.0f;
    public const float OffshoreRiseReachM = 90f;
    public const float ShallowStartM = 1.0f;
    public const float ShallowEndM = 11.0f;

    private const int ChannelCount = 4;
    private const int RiseChannel = 2;
    private const int ElevationChannel = 3;
    private readonly byte[] _survey;
    private readonly byte[] _shoreDistances;
    public ImageTexture Texture { get; }
    public ImageTexture ShoreDistance { get; }
    public float CellMeters { get; }
    public Rect2 Bounds { get; }
    public Vector4 GridMapping { get; }
    private readonly Vector2I _size;

    public CoastalBathymetry(CoastSurveyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var image = definition.Soundings ?? throw new ArgumentException("The coastal survey requires soundings.", nameof(definition));
        var shore = definition.ShoreDistance ?? throw new ArgumentException("The coastal survey requires signed shore distances.", nameof(definition));
        var grid = definition.Grid ?? throw new ArgumentException("The coastal survey requires a grid.", nameof(definition));
        grid.Validate();
        if (image.GetSize() != grid.Size || image.GetFormat() != Image.Format.Rgbah || shore.GetSize() != image.GetSize() || shore.GetFormat() != Image.Format.Rh)
            throw new ArgumentException("The sounding and distance images must use the same grid with RGBAh and Rh formats.", nameof(definition));
        float blendMeters = definition.OffshoreElevationBlendMeters;
        if (!float.IsFinite(blendMeters) || blendMeters < 0f || (blendMeters > 0f && image.HasMipmaps()))
            throw new ArgumentException("Offshore elevation blending requires a finite nonnegative width and soundings without mipmaps.", nameof(definition));
        CellMeters = grid.CellMeters;
        _size = grid.Size;
        Bounds = grid.Bounds;
        var span = Bounds.Size;
        GridMapping = new(1 / span.X, 1 / span.Y, -Bounds.Position.X / span.X, -Bounds.Position.Y / span.Y);
        _shoreDistances = shore.GetData();
        _survey = image.GetData();
        Texture = blendMeters > 0f ? CreateOffshoreBlendedTexture(blendMeters) : ImageTexture.CreateFromImage(image);
        ShoreDistance = ImageTexture.CreateFromImage(shore);
    }

    private ImageTexture CreateOffshoreBlendedTexture(float blendMeters)
    {
        // The clamped border texels must match the offshore shader fallback without changing the surveyed bed used by CPU queries.
        var renderData = (byte[])_survey.Clone();
        var pixels = MemoryMarshal.Cast<byte, Half>(renderData);
        int maxRings = (Math.Min(_size.X, _size.Y) + 1) / 2;
        int rings = Mathf.CeilToInt(Mathf.Min(blendMeters / CellMeters, maxRings));
        for (int ring = 0; ring < rings; ring++)
            BlendElevationRing(pixels, ring, Mathf.SmoothStep(0f, blendMeters, ring * CellMeters));
        using var image = Image.CreateFromData(_size.X, _size.Y, false, Image.Format.Rgbah, renderData);
        return ImageTexture.CreateFromImage(image);
    }

    private void BlendElevationRing(Span<Half> pixels, int ring, float surveyWeight)
    {
        int right = _size.X - 1 - ring, bottom = _size.Y - 1 - ring;
        for (int x = ring; x <= right; x++)
        {
            BlendElevation(pixels, x, ring, surveyWeight);
            if (bottom != ring) BlendElevation(pixels, x, bottom, surveyWeight);
        }
        for (int z = ring + 1; z < bottom; z++)
        {
            BlendElevation(pixels, ring, z, surveyWeight);
            if (right != ring) BlendElevation(pixels, right, z, surveyWeight);
        }
    }

    private void BlendElevation(Span<Half> pixels, int x, int z, float surveyWeight)
    {
        int elevation = (z * _size.X + x) * ChannelCount + ElevationChannel;
        const float offshoreElevation = -OffshoreDepthM;
        pixels[elevation] = (Half)Mathf.Lerp(offshoreElevation, (float)pixels[elevation], surveyWeight);
    }

    public static float ShoalingWeight(float depthM) => 1.0f - Mathf.SmoothStep(ShallowStartM, ShallowEndM, depthM);

    // Match local_wind_exposure in wave_particles.gdshaderinc. Land close upwind
    // shortens the open-water fetch more than a headland several wavelengths away.
    public float WindExposure(Vector2 point, Vector2 heading)
    {
        float shelter = 0;
        for (int i = 1; i <= 4; i++)
        {
            float depth = DepthAt(point - heading * (8.0f * i), 0);
            float land = 1.0f - Mathf.SmoothStep(-1.4f, 0.3f, depth);
            shelter = Mathf.Max(shelter, land * (1.0f - 0.17f * i));
        }
        return 1.0f - shelter;
    }

    public Vector2 Sample(Vector2 point) => SampleWaterColumn(point, 0);

    internal (float Distance, float Depth, float Rock) ShoreProfile(Vector2 point, float rise)
    {
        var (corner, next, weight) = SampleCell(point);
        var near = ShoreTexel(corner.X, corner.Y, rise).Lerp(ShoreTexel(next.X, corner.Y, rise), weight.X);
        var far = ShoreTexel(corner.X, next.Y, rise).Lerp(ShoreTexel(next.X, next.Y, rise), weight.X);
        var sample = near.Lerp(far, weight.Y);
        return (sample.X, sample.Y, sample.Z);
    }

    internal Vector2 ShoreNormal(Vector2 point)
    {
        Vector2 dx = Vector2.Right * CellMeters, dz = Vector2.Down * CellMeters;
        return new Vector2(ShoreProfile(point + dx, 0).Distance - ShoreProfile(point - dx, 0).Distance,
            ShoreProfile(point + dz, 0).Distance - ShoreProfile(point - dz, 0).Distance).Normalized();
    }

    private Vector3 ShoreTexel(int x, int z, float rise)
    {
        int texel = (z * _size.X + x) * sizeof(ushort);
        int start = texel * ChannelCount;
        float distance = (float)BitConverter.ToHalf(_shoreDistances, texel);
        float elevation = (float)BitConverter.ToHalf(_survey, start + ElevationChannel * sizeof(ushort));
        float rock = (float)BitConverter.ToHalf(_survey, start + sizeof(ushort));
        return new(distance, rise * RiseWeight(x, z) - elevation, rock);
    }

    public Vector2 SampleWaterColumn(Vector2 point, float offshoreRiseMeters)
    {
        var (corner, next, weight) = SampleCell(point);
        var near = Sounding(corner.X, corner.Y, offshoreRiseMeters).Lerp(Sounding(next.X, corner.Y, offshoreRiseMeters), weight.X);
        var far = Sounding(corner.X, next.Y, offshoreRiseMeters).Lerp(Sounding(next.X, next.Y, offshoreRiseMeters), weight.X);
        return near.Lerp(far, weight.Y);
    }

    internal float DepthAt(Vector2 point, float offshoreRiseMeters)
    {
        var (corner, next, weight) = SampleCell(point);
        float near = Mathf.Lerp(Depth(SoundingOffset(corner.X, corner.Y), offshoreRiseMeters),
            Depth(SoundingOffset(next.X, corner.Y), offshoreRiseMeters), weight.X);
        float far = Mathf.Lerp(Depth(SoundingOffset(corner.X, next.Y), offshoreRiseMeters),
            Depth(SoundingOffset(next.X, next.Y), offshoreRiseMeters), weight.X);
        return Mathf.Lerp(near, far, weight.Y);
    }

    public float OffshoreRiseAt(Vector2 point, float riseMeters)
    {
        var (corner, next, weight) = SampleCell(point);
        float near = Mathf.Lerp(RiseWeight(corner.X, corner.Y), RiseWeight(next.X, corner.Y), weight.X);
        float far = Mathf.Lerp(RiseWeight(corner.X, next.Y), RiseWeight(next.X, next.Y), weight.X);
        return riseMeters * Mathf.Lerp(near, far, weight.Y);
    }

    private (Vector2I, Vector2I, Vector2) SampleCell(Vector2 point)
    {
        if (!point.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(point));
        var last = _size - Vector2I.One;
        var grid = ((point - Bounds.Position) / CellMeters - Vector2.One * 0.5f).Clamp(Vector2.Zero, last);
        var corner = (Vector2I)grid.Floor();
        var next = (corner + Vector2I.One).Min(last);
        return (corner, next, grid - (Vector2)corner);
    }

    public Vector2 DepthGradient(Vector2 point, float offshoreRiseMeters = 0)
    {
        var east = Vector2.Right * CellMeters;
        var north = Vector2.Down * CellMeters;
        return new Vector2(DepthAt(point + east, offshoreRiseMeters) - DepthAt(point - east, offshoreRiseMeters),
            DepthAt(point + north, offshoreRiseMeters) - DepthAt(point - north, offshoreRiseMeters)) / (2.0f * CellMeters);
    }

    private Vector2 Sounding(int x, int z, float offshoreRiseMeters)
    {
        int offset = SoundingOffset(x, z);
        float rock = (float)BitConverter.ToHalf(_survey, offset + sizeof(ushort));
        return new Vector2(Depth(offset, offshoreRiseMeters), rock);
    }

    private float Depth(int offset, float offshoreRiseMeters)
    {
        float depth = (float)BitConverter.ToHalf(_survey, offset);
        float riseWeight = (float)BitConverter.ToHalf(_survey, offset + RiseChannel * sizeof(ushort));
        return Mathf.Lerp(MinDepthM, OffshoreDepthM, depth) + offshoreRiseMeters * riseWeight;
    }

    private int SoundingOffset(int x, int z) => (z * _size.X + x) * ChannelCount * sizeof(ushort);

    private float RiseWeight(int x, int z) =>
        (float)BitConverter.ToHalf(_survey, SoundingOffset(x, z) + RiseChannel * sizeof(ushort));
}
