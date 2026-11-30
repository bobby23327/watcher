using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalImpactGpuTiming : AsyncSceneTest
{
    private const int CellCount = 128, Warmup = 24, Samples = 120, PipelineDrain = 12;
    private const int FftSide = 64, TileRows = 3 * (FftSide + 1), Snapshots = 2, Bands = 2;
    private const float Step = 1f / 20f;
    private const string BeginMark = "coastal.compute.begin", EndMark = "coastal.compute.end";
    private readonly record struct Stamp(ulong StartCpu, ulong StartGpu, ulong EndGpu);
    private readonly ConcurrentQueue<Stamp> _stamps = new();
    private readonly List<double> _cpuUs = new();
    private ulong? _lastTimestampFrame;
    private RenderingDevice _device;

    protected override async Task RunTest()
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("GPU timestamps require Forward+.");
        using var water = InputMaterial();
        using var rising = Snapshot(true);
        using var falling = Snapshot(false);
        using var atlas = ImageTexture.CreateFromImage(rising);
        water.SetShaderParameter("fft_sea_field", atlas);
        using (var field = new CoastalImpactGpu())
        {
            field.Rebuild(Cells());
            for (int i = 0; i < Warmup + Samples; i++)
                await Observe(i, water, field, atlas, rising, falling);
            for (int i = 0; i < PipelineDrain; i++) { Readback(); await Frame(); }
            VerifyDispatch(field);
        }
        Report();
        await Frame();
        Quit();
    }

    private async Task Observe(int frame, ShaderMaterial water, CoastalImpactGpu field, ImageTexture atlas, Image rising, Image falling)
    {
        const int HalfCycle = 12;
        if (frame % HalfCycle == 0) atlas.Update((frame / HalfCycle) % 2 == 0 ? rising : falling);
        double clock = (frame + 1) * (double)Step;
        water.SetShaderParameter("fft_snapshot_timing", new Vector2(0.5f, 2 * Step));
        Readback();
        bool measured = frame >= Warmup;
        if (measured) Mark(BeginMark);
        long start = Stopwatch.GetTimestamp();
        field.Advance(clock, Vector2.Right, true, water);
        long finish = Stopwatch.GetTimestamp();
        if (measured)
        {
            Mark(EndMark);
            _cpuUs.Add(Stopwatch.GetElapsedTime(start, finish).TotalMicroseconds);
        }
        await Frame();
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private void Mark(string name) => RenderingServer.CallOnRenderThread(Callable.From(() => _device.CaptureTimestamp(name)));
    private void Readback() => RenderingServer.CallOnRenderThread(Callable.From(ReadAvailableFrame));

    private void ReadAvailableFrame()
    {
        ulong frame = _device.GetCapturedTimestampsFrame();
        if (_lastTimestampFrame == frame) return;
        _lastTimestampFrame = frame;
        uint count = _device.GetCapturedTimestampsCount();
        for (uint index = 1; index < count; index++)
        {
            if (_device.GetCapturedTimestampName(index) != EndMark || _device.GetCapturedTimestampName(index - 1) != BeginMark) continue;
            _stamps.Enqueue(new(_device.GetCapturedTimestampCpuTime(index - 1), _device.GetCapturedTimestampGpuTime(index - 1),
                _device.GetCapturedTimestampGpuTime(index)));
        }
    }

    private void Report()
    {
        var stamps = _stamps.ToArray();
        if (stamps.Length != Samples) throw new InvalidOperationException($"Expected {Samples} paired RD timestamps, found {stamps.Length}.");
        double ratio = (double)(stamps[^1].StartGpu - stamps[0].StartGpu) / (stamps[^1].StartCpu - stamps[0].StartCpu);
        // Some drivers expose GPU query nanoseconds. Cross-check the elapsed CPU/GPU frame clocks before reporting microseconds.
        double unitsPerUs = ratio > 100 ? 1000 : 1;
        if (Math.Abs(ratio / unitsPerUs - 1) > 0.2) throw new InvalidOperationException($"Ambiguous timestamp clock ratio {ratio}.");
        var gpuUs = stamps.Select(x => (x.EndGpu - x.StartGpu) / unitsPerUs).Order().ToArray();
        if (gpuUs[Samples / 2] <= 0) throw new InvalidOperationException("GPU timestamp resolution is insufficient.");
        _cpuUs.Sort();
        int p95 = (int)Math.Ceiling(Samples * 0.95) - 1;
        GD.Print($"Sparse coastal impacts, {CellCount} cells, {Samples} dispatches, {RenderingServer.GetVideoAdapterName()}. " +
            $"GPU median {Median(gpuUs):F3} us / P95 {gpuUs[p95]:F3} us. Advance CPU median {Median(_cpuUs):F3} us / P95 {_cpuUs[p95]:F3} us. " +
            $"GPU timestamp clock / CPU clock = {ratio:F3}.");
    }

    private static double Median(IReadOnlyList<double> values) => 0.5 * (values[Samples / 2 - 1] + values[Samples / 2]);

    private static CoastalImpactCell[] Cells() =>
        Enumerable.Range(0, CellCount).Select(i => new CoastalImpactCell(new Vector2((i % 16) * 6 - 48, (i / 16) * 6 - 24),
            Vector2.Left, CoastalImpactKind.Rock)).ToArray();

    private static void VerifyDispatch(CoastalImpactGpu field)
    {
        using var image = field.Events.GetImage();
        var sample = (Vector2I)Cells()[0].Position + Vector2I.One * (CoastalImpactGpu.Side / 2);
        if (image.GetPixelv(sample).B <= 0 || image.GetPixelv(sample + Vector2I.One).B > 0)
            throw new InvalidOperationException("The timed compute dispatch did not write a sparse impact.");
    }

    private static Image Snapshot(bool rising)
    {
        var image = Image.CreateEmpty(FftSide, Bands * Snapshots * TileRows, false, Image.Format.Rgbaf);
        image.Fill(new Color(0, 0, 0, 0));
        for (int frame = 0; frame < Snapshots; frame++)
        {
            float height = (frame == 1) == rising ? 1.1f : 0.85f;
            image.FillRect(new Rect2I(0, frame * Bands * TileRows, FftSide, FftSide + 1), new Color(0, height, 0, 0));
        }
        return image;
    }

    private static ShaderMaterial InputMaterial()
    {
        var water = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            #include "res://world/weather/wave_particles.gdshaderinc"
            #include "res://world/weather/fft_sampling.gdshaderinc"
            uniform float offshore_rise_m = 0.0;
            uniform float orbital_steepness = 0.8;
            """ } };
        water.SetShaderParameter("fft_sea_gains", Vector2.Right);
        water.SetShaderParameter("particle_wave_times", Vector2.Down);
        water.SetShaderParameter("particle_wave_gain", 0f);
        water.SetShaderParameter("swell_shelter_blend", 1f);
        water.SetShaderParameter("offshore_rise_m", 0f);
        water.SetShaderParameter("orbital_steepness", 0.8f);
        water.SetShaderParameter("swell_shelter_domain", new Vector4(-128, -128, 1f / 256, 1f / 256));
        water.SetShaderParameter("swell_shelter_field", Solid(256, 256, Image.Format.Rg8, Colors.White));
        water.SetShaderParameter("coastal_bed", Solid(320, 320, Image.Format.Rgbah, Colors.Black));
        water.SetShaderParameter("particle_wave_field", Solid(128, 256, Image.Format.Rf, Colors.Black));
        return water;
    }

    private static ImageTexture Solid(int width, int height, Image.Format format, Color value)
    {
        using var image = Image.CreateEmpty(width, height, false, format);
        image.Fill(value);
        return ImageTexture.CreateFromImage(image);
    }
}
