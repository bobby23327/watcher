using Godot;
using System;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private enum InkControl { Project, Pair, On, Off }
    private const string InkParameter = "wavelet_ink_strength";
    private InkControl _ink;
    private float _inkStrength;

    private void ConfigureInkComparison(string[] args)
    {
        if (args.Length == 4) return;
        _ink = (args[0], args[2], args[4]) switch
        {
            ("capture" or "motion", "4", "--ink-pair") => InkControl.Pair,
            ("timing", "4", "--ink-on") => InkControl.On,
            ("timing", "4", "--ink-off") => InkControl.Off,
            _ => throw new ArgumentException("Four-band capture/motion accepts --ink-pair. Timing accepts --ink-on or --ink-off.")
        };
        using var value = _water.GetShaderParameter(InkParameter);
        Require(value.VariantType == Variant.Type.Float, $"Production sea is missing the float {InkParameter}.");
        _inkStrength = value.AsSingle();
        Require(float.IsFinite(_inkStrength) && _inkStrength > 0f, "Paired replay requires positive authored wavelet ink.");
        float active = _ink == InkControl.Off ? 0f : _inkStrength;
        _water.SetShaderParameter(InkParameter, active);
        Write("ink", new { uniform = InkParameter, control = _ink.ToString(), authored = _inkStrength, active });
    }

    private async Task<Codes> CaptureWithoutInk(string prefix, Image full, Texture2D atlas)
    {
        var pose = _eye.GetCameraTransform();
        float waveSeconds = _sea.VoyageWaveSeconds;
        _water.SetShaderParameter(InkParameter, 0f);
        using var without = await Picture(prefix + "-no-ink", atlas);
        _water.SetShaderParameter(InkParameter, _inkStrength);
        Require(_sea.VoyageWaveSeconds == waveSeconds && _eye.GetCameraTransform().IsEqualApprox(pose)
            && _water.GetShaderParameter("fft_sea_field").As<Texture2D>() == atlas, "Ink pair lost its wave, pose or FFT snapshot.");
        full.Convert(Image.Format.Rgb8);
        return Difference(full, without);
    }
}
