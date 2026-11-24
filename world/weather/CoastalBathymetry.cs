using Godot;
using System;

public sealed class CoastalBathymetry
{
    public const string ResourcePath = "res://world/weather/coastal_bed.res";
    public const int Side = 320;
    public const float CellM = 1.0f;
    public const float MinDepthM = -2.0f;
    public const float OffshoreDepthM = 48.0f;
    public const float OffshoreRiseReachM = 90f;
    public const float HalfExtentM = Side * CellM * 0.5f;
    public const float ShallowStartM = 1.0f;
    public const float ShallowEndM = 11.0f;

    private const int ChannelCount = 4;
    private const int RiseChannel = 2;
    private readonly byte[] _survey;
    public ImageTexture Texture { get; }

    public CoastalBathymetry()
    {
        var image = GD.Load<Image>(ResourcePath) ?? throw new InvalidOperationException("The baked coastal soundings are missing.");
        if (image.GetSize() != new Vector2I(Side, Side) || image.GetFormat() != Image.Format.Rgbah)
            throw new InvalidOperationException("Rebake the coastal depth, rock and offshore rise survey with BakeCoastalBed.");
        _survey = image.GetData();
        Texture = ImageTexture.CreateFromImage(image);
    }

    public static float ShoalingWeight(float depthM) => 1.0f - Mathf.SmoothStep(ShallowStartM, ShallowEndM, depthM);

    // Match local_wind_exposure in wave_particles.gdshaderinc. Land close upwind
    // shortens the open-water fetch more than a headland several wavelengths away.
    public float WindExposure(Vector2 point, Vector2 heading)
    {
        float shelter = 0;
        for (int i = 1; i <= 4; i++)
        {
            float depth = Sample(point - heading * (8.0f * i)).X;
            float land = 1.0f - Mathf.SmoothStep(-1.4f, 0.3f, depth);
            shelter = Mathf.Max(shelter, land * (1.0f - 0.17f * i));
        }
        return 1.0f - shelter;
    }

    public Vector2 Sample(Vector2 point) => SampleWaterColumn(point, 0);

    public Vector2 SampleWaterColumn(Vector2 point, float offshoreRiseMeters)
    {
        var (corner, next, weight) = SampleCell(point);
        var near = Sounding(corner.X, corner.Y, offshoreRiseMeters).Lerp(Sounding(next.X, corner.Y, offshoreRiseMeters), weight.X);
        var far = Sounding(corner.X, next.Y, offshoreRiseMeters).Lerp(Sounding(next.X, next.Y, offshoreRiseMeters), weight.X);
        return near.Lerp(far, weight.Y);
    }

    public float OffshoreRiseAt(Vector2 point, float riseMeters)
    {
        var (corner, next, weight) = SampleCell(point);
        float near = Mathf.Lerp(RiseWeight(corner.X, corner.Y), RiseWeight(next.X, corner.Y), weight.X);
        float far = Mathf.Lerp(RiseWeight(corner.X, next.Y), RiseWeight(next.X, next.Y), weight.X);
        return riseMeters * Mathf.Lerp(near, far, weight.Y);
    }

    private static (Vector2I, Vector2I, Vector2) SampleCell(Vector2 point)
    {
        if (!point.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(point));
        var grid = (point / CellM + Vector2.One * ((Side - 1) * 0.5f)).Clamp(Vector2.Zero, Vector2.One * (Side - 1));
        var corner = (Vector2I)grid.Floor();
        var next = (corner + Vector2I.One).Min(new Vector2I(Side - 1, Side - 1));
        return (corner, next, grid - (Vector2)corner);
    }

    public Vector2 DepthGradient(Vector2 point, float offshoreRiseMeters = 0)
    {
        var east = Vector2.Right * CellM;
        var north = Vector2.Down * CellM;
        return new Vector2(SampleWaterColumn(point + east, offshoreRiseMeters).X - SampleWaterColumn(point - east, offshoreRiseMeters).X,
            SampleWaterColumn(point + north, offshoreRiseMeters).X - SampleWaterColumn(point - north, offshoreRiseMeters).X) / (2.0f * CellM);
    }

    private Vector2 Sounding(int x, int z, float offshoreRiseMeters)
    {
        int offset = (z * Side + x) * ChannelCount * sizeof(ushort);
        float depth = (float)BitConverter.ToHalf(_survey, offset);
        float rock = (float)BitConverter.ToHalf(_survey, offset + sizeof(ushort));
        float riseWeight = (float)BitConverter.ToHalf(_survey, offset + RiseChannel * sizeof(ushort));
        return new Vector2(Mathf.Lerp(MinDepthM, OffshoreDepthM, depth) + offshoreRiseMeters * riseWeight, rock);
    }

    private float RiseWeight(int x, int z) =>
        (float)BitConverter.ToHalf(_survey, ((z * Side + x) * ChannelCount + RiseChannel) * sizeof(ushort));
}
