using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private sealed class BandStats
    {
        internal int Pixels, Changed;
        internal double Existing, Reference, Error;

        internal void Add(double a, double b)
        {
            Pixels++;
            Existing += a;
            Reference += b;
            Error += Math.Abs(b - a);
            if (Math.Abs(b - a) >= 0.005) Changed++;
        }
    }

    private async Task<object[]> CaptureFilmMasks(ShaderMaterial mask, string prefix)
    {
        _sea.MaterialOverride = mask;
        mask.SetShaderParameter(DensityUniform, 0f);
        using var procedural = await Picture(prefix + "-mask-procedural");
        mask.SetShaderParameter(DensityUniform, 1f);
        using var reference = await Picture(prefix + "-mask-reference");
        _sea.MaterialOverride = _water;
        procedural.Convert(Image.Format.Rgb8);
        reference.Convert(Image.Format.Rgb8);
        var a = procedural.GetData();
        var b = reference.GetData();
        var stats = new BandStats[] { new(), new(), new() };
        for (int i = 0; i < a.Length; i += 3)
        {
            int tag = Band(a, i);
            if (tag < 0 || tag != Band(b, i)) continue;
            stats[tag].Add(DecodeGreen(a[i + 1]), DecodeGreen(b[i + 1]));
        }
        return stats.Select((band, index) => (object)new { range = new[] { "0-36", "36-88", "88+" }[index],
            pixels = band.Pixels, existing_sum = band.Existing, reference_sum = band.Reference,
            absolute_difference_sum = band.Error, changed_by_half_percent = band.Changed }).ToArray();
    }

    private static int Band(byte[] rgb, int i)
    {
        if (rgb[i + 2] < 250 || rgb[i + 1] > 188) return -1;
        return rgb[i] switch { <= 1 => 0, >= 186 and <= 189 => 1, >= 254 => 2, _ => -1 };
    }

    private static double DecodeGreen(byte code)
    {
        double s = code / 255d;
        return 2 * (s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4));
    }
}
