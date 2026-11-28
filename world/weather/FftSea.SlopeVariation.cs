using Godot;
using System;

public partial class FftSea
{
    private static readonly StringName SlopeVariationField = "fft_slope_variation";
    // The positive half of a two-RMS interval marks a gradual transition into rougher patches.
    private const float VariationFullWeightRms = 2f;
    private ImageTexture _slopeVariation;

    private void InitializeSlopeVariation(FftSeaTransform plan, FftSeaSpectrum swell, OffshoreSwellState initial)
    {
        using var image = CreateSlopeVariation(plan, swell, initial);
        if (_slopeVariation == null) _slopeVariation = ImageTexture.CreateFromImage(image);
        else _slopeVariation.Update(image);
    }

    private void BindSlopeVariation(ShaderMaterial material)
    {
        using var current = material.GetShaderParameter(SlopeVariationField);
        if (current.AsGodotObject() != _slopeVariation)
            material.SetShaderParameter(SlopeVariationField, _slopeVariation);
    }

    internal static Image CreateSlopeVariation(FftSeaTransform plan, FftSeaSpectrum swell, OffshoreSwellState initial)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(swell);
        initial.Validate();
        var coefficients = new Vector4[Side * Side];
        var seeds = new Vector4[swell.ModeCount];
        swell.WriteOffshoreSeeds(VariationSource(initial), seeds);
        for (int mode = 0; mode < seeds.Length; mode++)
        {
            int positive = swell.PositiveModes[mode];
            int negative = ((Side - positive / Side) % Side) * Side + (Side - positive % Side) % Side;
            // Reconstruct the real part of the initial travelling spectrum in both directions.
            float real = (seeds[mode].X + seeds[mode].Z) * 0.5f;
            coefficients[positive].X = coefficients[negative].X = real;
        }
        var spatial = plan.InversePair(coefficients);
        var image = Image.CreateFromData(Side, Side, false, Image.Format.R8, EncodeVariation(spatial));
        if (image.GenerateMipmaps() != Error.Ok)
        {
            image.Dispose();
            throw new InvalidOperationException("Failed to build the spectral slope variation mip chain.");
        }
        return image;
    }

    private static OffshoreSwellState VariationSource(OffshoreSwellState initial)
    {
        if (initial.RmsMeters > 0) return initial;
        // A sea opened in dead calm still needs its directional patch map when wind returns.
        var p = initial.Primary;
        return new(new SwellSource(p.Heading, p.PeakPeriodSeconds, 1f, p.SpreadPower), initial.Secondary);
    }

    private static byte[] EncodeVariation(Vector4[] spatial)
    {
        double sumSquares = 0;
        foreach (var sample in spatial) sumSquares += (double)sample.X * sample.X;
        var result = new byte[spatial.Length];
        if (!(sumSquares > 0 && double.IsFinite(sumSquares)))
            throw new InvalidOperationException("The initial swell needs finite spectral variation.");
        double scale = byte.MaxValue / (VariationFullWeightRms * Math.Sqrt(sumSquares / spatial.Length));
        for (int i = 0; i < result.Length; i++)
            result[i] = (byte)Math.Clamp(Math.Round(spatial[i].X * scale), 0, byte.MaxValue);
        return result;
    }
}
