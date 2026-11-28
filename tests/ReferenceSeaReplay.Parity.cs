using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private const int ProbeSide = 16;
    private const float ProbeWidth = 24f;
    private sealed record Parity(float grid_span_m, float max_cpu_gpu_height_error_m, double added_rms_height_m);

    private async Task<List<Parity>> MeasureParity(ReferenceSeaAtlas atlas, Texture2D control, ReferenceSeaAtlas.Band[] bands, float clock)
    {
        var result = new List<Parity>();
        var fft = _sea.GetNode<FftSea>("FFTSea");
        var view = FoamTransport.CreateField(new(ProbeSide, ProbeSide), GD.Load<Shader>("res://tests/reference_sea_orbits.gdshader"), out var pass);
        _station.AddChild(view);
        fft.BindTo(pass);
        pass.SetShaderParameter("probe_center", Chart);
        pass.SetShaderParameter("probe_width", ProbeWidth);
        pass.SetShaderParameter("probe_clock", clock);
        foreach (float span in new float[] { 0f, 0.6f, 4f })
        {
            pass.SetShaderParameter("probe_span", span);
            atlas.BindContributions(pass);
            using var full = await SamplePass(view, pass, atlas.Texture);
            atlas.BindContributions(pass, 2, 2);
            using var low = await SamplePass(view, pass, control);
            var parity = CompareDisplacement(fft, span, full, low);
            Require(parity.max_cpu_gpu_height_error_m < 0.01f, $"CPU/GPU surface mismatch at {span} m: {parity}.");
            if (span == 0 && bands.Length == 4 && bands[2].rms_height_m > 0.005)
                Require(parity.added_rms_height_m > 0.001, "Occupied extra FFT bands never reached the GPU water surface.");
            result.Add(parity);
        }
        view.QueueFree();
        await ToSignal(view, Node.SignalName.TreeExited);
        return result;
    }

    private async Task<Image> SamplePass(SubViewport view, ShaderMaterial pass, Texture2D atlas)
    {
        pass.SetShaderParameter("fft_sea_field", atlas);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Draw();
        return view.GetTexture().GetImage();
    }

    private static Parity CompareDisplacement(FftSea fft, float span, Image full, Image low)
    {
        float max = 0f;
        double added2 = 0;
        for (int z = 0; z < ProbeSide; z++)
        for (int x = 0; x < ProbeSide; x++)
        {
            var source = Chart + ((new Vector2(x + 0.5f, z + 0.5f) / ProbeSide) - Vector2.One * 0.5f) * ProbeWidth;
            float rendered = full.GetPixel(x, z).G;
            float difference = rendered - low.GetPixel(x, z).G;
            max = Math.Max(max, Math.Abs(fft.SampleDisplacement(source, span).Y - rendered));
            added2 += difference * difference;
        }
        return new(span, max, Math.Sqrt(added2 / (ProbeSide * ProbeSide)));
    }
}
