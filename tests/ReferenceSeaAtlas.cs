using Godot;
using System;
using System.Linq;
using System.Runtime.InteropServices;

internal sealed class ReferenceSeaAtlas
{
    private const int Side = FftSea.Side, Layer = FftSeaSpectrum.LayerSamples, Tile = Layer * FftSeaSpectrum.LayersPerTile;
    private const int Count = Side * Side, PatchSide = 8;
    private readonly Vector4[] _values;
    private readonly float[] _domains, _gains;
    private readonly float _blend, _seconds;
    private readonly Vector4 _contributions;
    internal int Bands { get; }
    internal int Height { get; }
    internal Texture2D Texture { get; }
    internal sealed record Band(string name, float domain_m, float gain_m, double rms_height_m, double rms_slope,
        double rms_vertical_speed_mps, double? peak_shell_wavelength_m, double patch_rms_p10_m, double patch_rms_p90_m);

    internal ReferenceSeaAtlas(ShaderMaterial water)
    {
        Texture = water.GetShaderParameter("fft_sea_field").As<Texture2D>();
        using var image = Texture.GetImage();
        Height = image.GetHeight();
        Bands = CountBands(Texture);
        if (image.GetFormat() != Image.Format.Rgbaf) throw new InvalidOperationException("The shared FFT atlas must be RGBA32F.");
        _contributions = Bands == 4 ? ReadContributions(water) : Vector4.One;
        _values = MemoryMarshal.Cast<byte, Vector4>(image.GetData()).ToArray();
        var domain = water.GetShaderParameter("fft_domain_m").AsVector2();
        var gain = water.GetShaderParameter("fft_sea_gains").AsVector2();
        using var snapshotTiming = water.GetShaderParameter("fft_snapshot_timing");
        var timing = snapshotTiming.AsVector2();
        if (snapshotTiming.VariantType != Variant.Type.Vector2 || !timing.IsFinite() || timing.X is < 0f or > 1f || timing.Y <= 0f)
            throw new InvalidOperationException("The shared FFT atlas requires a bounded blend and positive interval.");
        _domains = ReadDomains(water, domain);
        using var detailRms = water.GetShaderParameter("fft_detail_rms_m");
        var detail = detailRms.VariantType == Variant.Type.Vector2 ? detailRms.AsVector2() : -Vector2.One;
        _gains = [gain.X, gain.Y, detail.X < 0f ? 0.24f * gain.Y : detail.X, detail.Y < 0f ? 0.08f * gain.Y : detail.Y];
        _seconds = timing.Y;
        _blend = timing.X;
    }

    private float[] ReadDomains(ShaderMaterial water, Vector2 domain)
    {
        if (Bands == 2) return [domain.X, domain.Y];
        using var parameter = water.GetShaderParameter("fft_detail_scale_m");
        var scale = parameter.AsVector4();
        if (!scale.IsFinite() || scale.X <= 0f || scale.Y <= 0f)
            throw new InvalidOperationException("The short-wave diagnostics require both published tile domains.");
        return [domain.X, domain.Y, scale.X, scale.Y];
    }

    internal static int CountBands(Texture2D texture)
    {
        int count = texture.GetHeight() * Side / (2 * Tile);
        if (count is not (2 or 4) || texture.GetHeight() * Side != 2 * count * Tile || texture.GetWidth() != Side)
            throw new InvalidOperationException("Unexpected shared FFT atlas dimensions.");
        return count;
    }

    private static Vector4 ReadContributions(ShaderMaterial water)
    {
        using var value = water.GetShaderParameter("fft_band_contributions");
        if (value.VariantType != Variant.Type.Vector4)
            throw new InvalidOperationException("Four-band isolation requires the published optical contribution weights.");
        return value.AsVector4();
    }

    internal void BindContributions(ShaderMaterial material, int first = 4, int count = 0)
    {
        if (Bands == 2) return;
        var weights = _contributions;
        for (int i = first; i < first + count; i++) weights[i] = 0f;
        material.SetShaderParameter("fft_band_contributions", weights);
    }

    internal Band Analyze(int band)
    {
        string[] names = ["long", "wind", "chop", "ripple"];
        var heights = new Vector4[Count];
        var patches = new double[Count / (PatchSide * PatchSide)];
        double h2 = 0, slope2 = 0, speed2 = 0;
        for (int i = 0; i < Count; i++)
        {
            int first = band * Tile + i;
            float h = HeightAt(first, band);
            float speed = (_values[first + Bands * Tile].Y - _values[first].Y) * _gains[band] / _seconds;
            float dx = HeightAt(first + Layer, band), dz = HeightAt(first + 2 * Layer, band);
            h2 += h * h;
            slope2 += dx * dx + dz * dz;
            speed2 += speed * speed;
            heights[i].X = h;
            patches[i / Side / PatchSide * (Side / PatchSide) + i % Side / PatchSide] += h * h;
        }
        Array.Sort(patches);
        double PatchRms(int idx) => Math.Sqrt(patches[idx]) / PatchSide;
        return new(names[band], _domains[band], _gains[band], Math.Sqrt(h2 / Count), Math.Sqrt(slope2 / Count),
            Math.Sqrt(speed2 / Count), PeakWavelength(heights, band), PatchRms(patches.Length / 10), PatchRms(9 * patches.Length / 10));
    }

    private float HeightAt(int firstIndex, int band) =>
        Mathf.Lerp(_values[firstIndex].Y, _values[firstIndex + Bands * Tile].Y, _blend) * _gains[band];

    internal double? ShortSlopeAxisRatio()
    {
        double xx = 0d, xz = 0d, zz = 0d;
        for (int band = 2; band < Bands; band++)
        for (int i = 0; i < Count; i++)
        {
            int at = band * Tile + i;
            float dx = HeightAt(at + Layer, band), dz = HeightAt(at + 2 * Layer, band);
            xx += dx * dx; xz += dx * dz; zz += dz * dz;
        }
        double trace = xx + zz, spread = Math.Sqrt((xx - zz) * (xx - zz) + 4 * xz * xz);
        return trace <= 1e-16 ? null : Math.Sqrt(Math.Max(0, trace - spread) / (trace + spread));
    }

    private double? PeakWavelength(Vector4[] heights, int band)
    {
        // For real heights the inverse transform has the same power as the forward one up to scale.
        var bins = new FftSeaTransform(Side).InversePair(heights);
        var shells = new double[Side];
        for (int i = 1; i < Count; i++)
        {
            int x = Math.Min(i % Side, Side - i % Side), z = Math.Min(i / Side, Side - i / Side);
            int radialBin = (int)Math.Round(Math.Sqrt(x * x + z * z));
            shells[radialBin] += bins[i].X * bins[i].X + bins[i].Y * bins[i].Y;
        }
        int peak = Array.IndexOf(shells, shells.Max());
        return peak > 0 ? _domains[band] / peak : null;
    }

    internal ImageTexture WithoutDetail(int firstBand = 2, int bandCount = 2)
    {
        var buffer = (Vector4[])_values.Clone();
        for (int end = 0; end < 2; end++)
        for (int band = firstBand; band < Math.Min(Bands, firstBand + bandCount); band++)
            Array.Clear(buffer, (end * Bands + band) * Tile, Tile);
        using var image = Image.CreateFromData(Side, Height, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(buffer.AsSpan()).ToArray());
        return ImageTexture.CreateFromImage(image);
    }
}
