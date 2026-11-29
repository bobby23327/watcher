using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private sealed record Codes(double rgb_mean, int changed_by_two, int maximum);

    private async Task Capture()
    {
        var phases = new List<object>();
        for (int index = 0; index < 3; index++)
        {
            Pose(Views[0]);
            if (index > 0) await Advance(PhaseStride);
            phases.Add(await CapturePhase(index));
        }
        Write("capture", phases);
    }

    private async Task<object> CapturePhase(int phase)
    {
        float seconds = _sea.VoyageWaveSeconds;
        var atlas = new ReferenceSeaAtlas(_water, seconds);
        var bands = Enumerable.Range(0, atlas.Bands).Select(atlas.Analyze).ToArray();
        using var lowerOnly = atlas.WithoutDetail();
        var views = new List<object>();
        foreach (var view in Views)
            views.Add(await CaptureView(atlas, lowerOnly, view, phase));
        var parity = await MeasureParity(atlas, lowerOnly, bands, seconds);
        Require(_sea.VoyageWaveSeconds == seconds && _water.GetShaderParameter("fft_sea_field").As<Texture2D>() == atlas.Texture,
            "Wave time or the published GPU atlas changed during a paired sample.");
        return new { phase, wave_seconds = seconds, atlas_side = FftSea.Side, atlas_height = atlas.Height, bands, views, parity };
    }

    private async Task<object> CaptureView(ReferenceSeaAtlas atlas, Texture2D lowerOnly, (string Name, float Height, float Pitch) view, int phase)
    {
        Pose(view);
        // GetCameraTransform follows the last presented pose until the render server observes the new camera.
        await Draw();
        _sea._Process(0);
        await Draw();
        var camera = _eye.GetCameraTransform();
        string prefix = $"{view.Name}-{phase:D2}";
        using var full = await Picture(prefix, atlas.Texture);
        var isolation = _ink == InkControl.Pair
            ? new Dictionary<string, Codes> { ["ink"] = await CaptureWithoutInk(prefix, full, atlas.Texture) }
            : await CompareSurfaceContributors(atlas, lowerOnly, full, prefix, phase, view.Name);
        Require(camera.IsEqualApprox(_eye.GetCameraTransform()), $"The camera moved during the {prefix} surface texture swap.");
        return new { name = view.Name, camera = camera.ToString(), codes = isolation };
    }

    private async Task<Dictionary<string, Codes>> CompareSurfaceContributors(ReferenceSeaAtlas atlas, Texture2D lowerOnly,
        Image full, string prefix, int phase, string viewName)
    {
        var isolation = new Dictionary<string, Codes> { ["both"] = await WithoutBands(atlas, lowerOnly, full, prefix + "-two", 2, 2) };
        if (phase == 0 && viewName == "near" && atlas.Bands == 4)
        {
            for (int band = 2; band <= 3; band++)
            {
                string label = band == 2 ? "chop" : "ripple";
                using var isolate = atlas.WithoutDetail(band, 1);
                isolation[label] = await WithoutBands(atlas, isolate, full, prefix + "-without-" + label, band, 1);
            }
        }
        if (phase == 0) await CaptureOptics(prefix, full, atlas.Texture, isolation);
        return isolation;
    }

    private async Task<Codes> WithoutBands(ReferenceSeaAtlas atlas, Texture2D retained, Image full, string name, int first, int count)
    {
        // The atlas carries displaced geometry. The material weights also carry unresolved slope energy.
        atlas.BindContributions(_water, first, count);
        using var reduced = await Picture(name, retained);
        atlas.BindContributions(_water);
        _water.SetShaderParameter("fft_sea_field", atlas.Texture);
        return Difference(full, reduced);
    }

    private async Task CaptureOptics(string prefix, Image full, Texture2D atlas, Dictionary<string, Codes> isolation)
    {
        await CompareParameter("sea_reference_optics", prefix, full, atlas, isolation);
        await CompareParameter("slope_variation_strength", prefix, full, atlas, isolation);
        var normalSun = _sun.RotationDegrees;
        _sun.RotationDegrees = new(-16f, 0f, 0f);
        _sea.UpdateScattering(_sun, _eye.Environment);
        using var lowSun = await Picture(prefix + "-low-sun", atlas);
        await CompareParameter("sea_reference_optics", prefix + "-low-sun", lowSun, atlas, isolation);
        _sun.RotationDegrees = normalSun;
        _sea.UpdateScattering(_sun, _eye.Environment);
    }

    private async Task CompareParameter(string name, string prefix, Image full, Texture2D atlas, Dictionary<string, Codes> isolation)
    {
        using var value = _water.GetShaderParameter(name);
        if (value.VariantType == Variant.Type.Nil) return;
        _water.SetShaderParameter(name, 0f);
        string label = prefix + "-without-" + name;
        using var previous = await Picture(label, atlas);
        isolation[label] = Difference(full, previous);
        _water.SetShaderParameter(name, value);
    }

    private async Task<Image> Picture(string name, Texture2D atlas)
    {
        _water.SetShaderParameter("fft_sea_field", atlas);
        await Draw();
        await Draw();
        var capture = SdrReferenceCapture.Read(Root);
        capture.Convert(Image.Format.Rgb8);
        if (capture.SavePng(Path.Combine(_output, name + ".png")) != Error.Ok)
            throw new IOException($"Cannot write sea view {name}.");
        return capture;
    }

    private static Codes Difference(Image a, Image b)
    {
        byte[] first = a.GetData(), second = b.GetData();
        long sum = 0;
        int peak = 0, changed = 0;
        for (int i = 0; i < first.Length; i += 3)
        {
            int red = Math.Abs(first[i] - second[i]), green = Math.Abs(first[i + 1] - second[i + 1]);
            int blue = Math.Abs(first[i + 2] - second[i + 2]);
            int maximum = Math.Max(red, Math.Max(green, blue));
            peak = Math.Max(peak, maximum);
            if (maximum >= 2) changed++;
            sum += red + green + blue;
        }
        return new((double)sum / first.Length, changed, peak);
    }
}
