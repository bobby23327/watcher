using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private sealed record View(string Label, float Height, float Pitch);
    private sealed record Difference(double rgb_mean_codes, int pixels_at_least_two_codes, int peak_channel_codes);
    private sealed record Shot(string view, int shot, float wave_seconds, string camera, Difference film_effect, Difference texture_effect, object[] bands);
    private static readonly View[] Views = [new("close", 5f, 26f), new("transition", 19f, 24f), new("deep", 26f, 15f)];
    private const int ShotInterval = 24;
    private const float MeasurableFilm = 0.025f;
    private const float QuietSource = 0.005f;

    private async Task Capture()
    {
        var shots = new List<Shot>();
        var water = new List<object>();
        Field? prior = null;
        int transitions = 0;
        for (int shot = 0; shot < 3; shot++)
        {
            Pose(Probe, 5f, 19f);
            if (shot > 0) await Advance(ShotInterval);
            var field = ReadField();
            water.Add(DescribeField(field, shot));
            if (prior.HasValue) transitions += DocumentTrailingCells(prior.Value, field, shot);
            prior = field;
            using var mask = CoverageProbe(true);
            foreach (var view in Views)
                shots.Add(await CaptureView(view, shot, mask));
            if (shot == 0)
            {
                await CaptureDerivatives();
                await CheckShelfFade();
            }
        }
        Require(transitions > 0, "No sampled crest became source-free residual foam.");
        Require(shots.Any(s => s.film_effect.pixels_at_least_two_codes > 0), "The history produced no visible surface change.");
        Require(shots.Any(s => s.texture_effect.pixels_at_least_two_codes > 0), "The reference density produced no visible surface change.");
        WriteJson("capture", new { after_crest_samples = transitions, water, shots });
        GD.Print($"Recorded paired beauty frames and source/film maps with {transitions} cells observed after a crest.");
    }

    private async Task<Shot> CaptureView(View view, int shot, ShaderMaterial mask)
    {
        Pose(Probe, view.Height, view.Pitch);
        var domain = CurrentDomain;
        var texture = _water.GetShaderParameter(HistoryUniform).As<Texture2D>();
        float seconds = _sea.VoyageWaveSeconds;
        string prefix = $"{view.Label}-{shot:D2}";
        _water.SetShaderParameter(DomainUniform, Vector4.Zero);
        using var empty = await Picture(prefix + "-instant");
        _water.SetShaderParameter(DomainUniform, domain);
        _water.SetShaderParameter(DensityUniform, 0f);
        using var procedural = await Picture(prefix + "-procedural");
        _water.SetShaderParameter(DensityUniform, 1f);
        using var reference = await Picture(prefix + "-reference");
        Require(_sea.VoyageWaveSeconds == seconds && CurrentDomain == domain && _water.GetShaderParameter(HistoryUniform).As<Texture2D>() == texture,
            "The camera A/B pair did not share a wave phase, domain and history texture.");
        var bands = await CaptureFilmMasks(mask, prefix);
        return new(view.Label, shot, seconds, _eye.GetCameraTransform().ToString(),
            PixelDifference(empty, procedural), PixelDifference(procedural, reference), bands);
    }

    private object DescribeField(Field field, int shot)
    {
        int tails = 0, strongest = Array.IndexOf(field.Film, field.Film.Max());
        var density = new byte[field.Film.Length * 3];
        for (int i = 0; i < field.Film.Length; i++)
        {
            if (field.Film[i] >= MeasurableFilm && field.Source[i] <= QuietSource) tails++;
            density[3 * i] = (byte)Math.Clamp(Math.Round(field.Source[i] * 255f), 0, 255);
            density[3 * i + 1] = (byte)Math.Clamp(Math.Round(field.Film[i] * 255f), 0, 255);
        }
        using var image = Image.CreateFromData(field.Side, field.Side, false, Image.Format.Rgb8, density);
        string name = $"field-{shot:D2}.png";
        Require(image.SavePng(Path.Combine(_output, name)) == Error.Ok, $"Cannot write {name}.");
        return new { shot, wave_seconds = _sea.VoyageWaveSeconds, chart_domain = field.Domain.ToString(),
            side = field.Side, film_max = field.Film[strongest], film_mean = field.Film.Average(), source_free_film_cells = tails };
    }

    private int DocumentTrailingCells(Field old, Field now, int shot)
    {
        Require(now.Domain == old.Domain, "The stationary crest/film comparison changed chart windows.");
        var cells = Enumerable.Range(0, now.Film.Length)
            .Where(i => old.Source[i] > 0.20f && now.Source[i] <= QuietSource && now.Film[i] >= MeasurableFilm)
            .OrderByDescending(i => now.Film[i]).ToArray();
        if (cells.Length > 0)
        {
            int i = cells[0];
            var point = new Vector2(i % now.Side + 0.5f - now.Side / 2f, i / now.Side + 0.5f - now.Side / 2f) * now.Cell;
            var chart = point + new Vector2(now.Domain.X, now.Domain.Y);
            GD.Print($"Frame {shot} chart {chart} source {old.Source[i]:F3}->{now.Source[i]:F3}, residual {now.Film[i]:F3} ({cells.Length} cells).");
        }
        return cells.Length;
    }

    private async Task<Image> Picture(string name)
    {
        await Draw();
        await Draw();
        var image = SdrReferenceCapture.Read(Root);
        Require(image.SavePng(Path.Combine(_output, name + ".png")) == Error.Ok, $"Cannot save {name}.");
        return image;
    }

    private static Difference PixelDifference(Image a, Image b)
    {
        a.Convert(Image.Format.Rgb8);
        b.Convert(Image.Format.Rgb8);
        var first = a.GetData();
        var second = b.GetData();
        long sum = 0;
        int changed = 0, peak = 0;
        for (int i = 0; i < first.Length; i += 3)
        {
            int red = Math.Abs(first[i] - second[i]), green = Math.Abs(first[i + 1] - second[i + 1]);
            int blue = Math.Abs(first[i + 2] - second[i + 2]);
            int difference = Math.Max(red, Math.Max(green, blue));
            if (difference >= 2) changed++;
            peak = Math.Max(peak, difference);
            sum += red + green + blue;
        }
        return new((double)sum / first.Length, changed, peak);
    }
}
