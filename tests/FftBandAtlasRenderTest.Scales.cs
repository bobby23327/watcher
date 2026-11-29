using Godot;
using System;
using System.Threading.Tasks;

public partial class FftBandAtlasRenderTest
{
    private static readonly Vector4 AuthoredScale = new(31f, 11f, 6f, 2.2f);
    private const int WaterlineSamples = 12;
    private const float ProbeWidthMeters = 76f, TestClock = 3.375f;

    internal static SeaWaveProfile ScaledDetailProfile(float chopGain, float rippleGain)
    {
        var profile = new SeaWaveProfile { SwellContribution = 0f, WindSeaContribution = 0f,
            ChopContribution = chopGain, RippleContribution = rippleGain };
        profile.Chop.DomainMeters = AuthoredScale.X;
        profile.Ripple.DomainMeters = AuthoredScale.Y;
        profile.Chop.PeakWavelengthMeters = AuthoredScale.Z;
        profile.Ripple.PeakWavelengthMeters = AuthoredScale.W;
        return profile;
    }

    private async Task CheckAuthoredDetailScales()
    {
        var shader = GD.Load<Shader>("res://tests/ocean_waterline.gdshader");
        var field = FoamTransport.CreateField(new(WaterlineSamples, WaterlineSamples), shader, out var pass);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        pass.SetShaderParameter("swell_grid_half_intervals", 127.5f);
        pass.SetShaderParameter("swell_grid_cell_m", 0.22f);
        pass.SetShaderParameter("wave_clock", TestClock);
        pass.SetShaderParameter("orbital_steepness", 1f);
        pass.SetShaderParameter("domain_meters", ProbeWidthMeters);
        for (int band = 0; band < 2; band++)
        {
            using var profile = ScaledDetailProfile(band == 0 ? 4f : 0f, band == 1 ? 9f : 0f);
            var sea = new FftSea();
            Root.AddChild(sea);
            profile.Configure(sea);
            sea.Setup(Vector2.Right);
            sea.UpdateField(TestClock, Vector2.Zero, 1f);
            sea.BindTo(pass);
            CheckScaleAndPeriod(sea, pass, band);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = field.GetTexture().GetImage();
            CheckScaledWaterline(sea, image, band);
            sea.Free();
        }
        field.Free();
        CheckInvalidScale();
    }

    private static void CheckScaleAndPeriod(FftSea sea, ShaderMaterial material, int band)
    {
        if (material.GetShaderParameter("fft_detail_scale_m").AsVector4() != AuthoredScale)
            throw new InvalidOperationException("The material did not receive both authored tile domains and wavelengths.");
        var shift = new Vector2(AuthoredScale[band], -AuthoredScale[band]);
        var full = sea.SampleDisplacement(Source, 0f);
        var repeated = sea.SampleDisplacement(Source + shift, 0f);
        var halfway = sea.SampleDisplacement(Source, 2f * AuthoredScale[2 + band] / Mathf.Tau);
        if (full.Length() < 0.002f || full.DistanceTo(repeated) > 0.00002f || halfway.DistanceTo(0.5f * full) > 0.00002f)
            throw new InvalidOperationException($"FFT band {band + 2} disagrees with its period or its spatial filter.");
        using var water = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader") };
        sea.BindTo(water);
        var measured = new ReferenceSeaAtlas(water, TestClock).Analyze(band + 2);
        if (measured.domain_m != AuthoredScale[band] || measured.peak_shell_wavelength_m is not > 0.0)
            throw new InvalidOperationException($"The measured short-wave spectrum has the wrong domain or peak: {measured}.");
        GD.Print($"Authored FFT {measured.name}: independently measured dominant wavelength {measured.peak_shell_wavelength_m:F3} m, " +
            $"RMS height {measured.rms_height_m:F4} m, RMS slope {measured.rms_slope:F4}.");
    }

    private static void CheckScaledWaterline(FftSea sea, Image image, int band)
    {
        var grid = new OceanSurfaceGrid(127.5f, 0.22f);
        float maximumError = 0f, signal = 0f;
        for (int z = 0; z < WaterlineSamples; z++)
        for (int x = 0; x < WaterlineSamples; x++)
        {
            var source = ((new Vector2(x + 0.5f, z + 0.5f) / WaterlineSamples) - Vector2.One * 0.5f) * ProbeWidthMeters;
            float span = grid.SpanAtRadius(Mathf.Max(Mathf.Abs(source.X), Mathf.Abs(source.Y)));
            Vector3 cpu = sea.SampleDisplacement(source, span);
            var orbit = grid.LimitOrbit(source, new Vector2(cpu.X, cpu.Z));
            Color sample = image.GetPixel(x, z);
            maximumError = Mathf.Max(maximumError, new Vector3(orbit.X, cpu.Y, orbit.Y).DistanceTo(new Vector3(sample.R, sample.G, sample.B)));
            signal = Mathf.Max(signal, Mathf.Abs(sample.G));
        }
        if (!float.IsFinite(maximumError) || signal < 0.01f || maximumError > 0.0015f)
            throw new InvalidOperationException($"FFT band {band + 2} CPU/GPU waterline error {maximumError} m, signal {signal} m.");
        GD.Print($"Authored FFT domain {AuthoredScale[band]} m / peak {AuthoredScale[2 + band]} m: " +
            $"{WaterlineSamples * WaterlineSamples} mesh waterline samples, max XYZ error {maximumError:F6} m, height {signal:F4} m.");
    }

    private static void CheckInvalidScale()
    {
        try
        {
            _ = new FftSeaSpectrum(new FftSeaTransform(Side), 32f, 0.25f, Vector2.Right, 127, band: FftSeaSpectrum.Band.WindChop);
        }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "peakLength") { return; }
        throw new InvalidOperationException("The detail spectrum accepted a wavelength shorter than a resolvable FFT mode.");
    }
}
