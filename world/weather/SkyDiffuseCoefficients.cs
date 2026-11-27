using Godot;
using System;

internal readonly record struct SkyDiffuseCoefficients(Vector3 Mean, Vector3 East, Vector3 Up, Vector3 South)
{
    private const int RgbaHalfPixelSize = 4 * sizeof(ushort);
    private const float LambertianMean = 0.25f;
    private const float LambertianDipole = 0.5f;

    internal Vector3 At(Vector3 normal) => (Mean + East * normal.X + Up * normal.Y + South * normal.Z)
        .Max(Vector3.Zero) / Mathf.Pi;

    internal void Apply(ShaderMaterial material)
    {
        material.SetShaderParameter("sky_diffuse_l0", Mean);
        material.SetShaderParameter("sky_diffuse_l1_east", East);
        material.SetShaderParameter("sky_diffuse_l1_up", Up);
        material.SetShaderParameter("sky_diffuse_l1_south", South);
    }

    internal static SkyDiffuseCoefficients Project(ReadOnlySpan<byte> pixels, int side)
    {
        if (side <= 0 || pixels.Length != side * side * RgbaHalfPixelSize)
            throw new ArgumentException("Sky irradiance requires a square RGBA half-float capture.", nameof(pixels));
        Vector3 mean = Vector3.Zero, east = Vector3.Zero, up = Vector3.Zero, south = Vector3.Zero;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            var ray = Direction((x + 0.5f) / side, (y + 0.5f) / side);
            var radiance = ReadPixel(pixels.Slice((y * side + x) * RgbaHalfPixelSize, RgbaHalfPixelSize));
            var flux = radiance * SolidAngle(x, y, side);
            mean += flux;
            east += flux * ray.X;
            up += flux * ray.Y;
            south += flux * ray.Z;
        }
        return new(mean * LambertianMean, east * LambertianDipole, up * LambertianDipole, south * LambertianDipole);
    }

    internal static Vector3 Direction(float u, float v)
    {
        float x = u + v - 1f, z = u - v;
        return new Vector3(x, 1f - Mathf.Abs(x) - Mathf.Abs(z), z).Normalized();
    }

    private static float SolidAngle(int x, int y, int side)
    {
        float x0 = x / (float)side, x1 = (x + 1f) / side, y0 = y / (float)side, y1 = (y + 1f) / side;
        var a = Direction(x0, y0);
        var b = Direction(x1, y0);
        var c = Direction(x1, y1);
        var d = Direction(x0, y1);
        return TriangleAngle(a, b, c) + TriangleAngle(a, c, d);
    }

    private static float TriangleAngle(Vector3 a, Vector3 b, Vector3 c) =>
        2f * Mathf.Atan2(Mathf.Abs(a.Dot(b.Cross(c))), 1f + a.Dot(b) + b.Dot(c) + c.Dot(a));

    private static Vector3 ReadPixel(ReadOnlySpan<byte> rgba) => new(
        (float)BitConverter.ToHalf(rgba), (float)BitConverter.ToHalf(rgba[sizeof(ushort)..]),
        (float)BitConverter.ToHalf(rgba[(2 * sizeof(ushort))..]));
}
