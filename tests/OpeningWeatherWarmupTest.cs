using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class OpeningWeatherWarmupTest : AsyncSceneTest
{
    private const int ExpectedPipelines = 2;
    private const int WarmupFrameLimit = 6;
    private const float FrameSeconds = 1f / 60f;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || RenderingServer.GetCurrentRenderingDriverName() != "d3d12")
            throw new NotSupportedException("Opening weather preparation requires Forward+ Direct3D 12.");
        await DrawFrame();
        bool reference = Array.IndexOf(OS.GetCmdlineUserArgs(), "--without-preparation") >= 0;
        if (!reference) await VerifyWarmup();
        await VerifyFirstUse(reference ? ExpectedPipelines : 0);
        Quit();
    }

    private async Task VerifyWarmup()
    {
        double before = CanvasPipelines();
        long start = Stopwatch.GetTimestamp();
        var warmup = OpeningWeatherWarmup.Create();
        Root.AddChild(warmup);
        for (int frame = 0; frame < WarmupFrameLimit && !warmup.Complete; frame++) await DrawFrame();
        if (!warmup.Complete || warmup.GetChildCount() != 0)
            throw new InvalidOperationException("Opening weather preparation did not draw and release its targets.");
        CheckPipelines("Opening weather preparation", before, ExpectedPipelines, start);
    }

    private async Task VerifyFirstUse(int expected)
    {
        using var water = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader") };
        using var sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/sky_composited.gdshader") };
        var foam = new FoamTransport();
        var reflection = new SeaSkyReflection();
        Root.AddChild(foam);
        Root.AddChild(reflection);
        foam.Setup(Vector2.Right);
        reflection.Bind(sky, water);
        double before = CanvasPipelines();
        long start = Stopwatch.GetTimestamp();
        foam.UpdateTransport(FrameSeconds, FrameSeconds, Vector2.Zero, water);
        reflection.Update(Vector3.Up, Vector3.Up, WeatherPreset.SeaBreeze, 0f, FrameSeconds);
        await DrawFrame();
        CheckPipelines("First live foam and sky draw", before, expected, start);
    }

    private static double CanvasPipelines() => Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas);

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void CheckPipelines(string stage, double before, int expected, long start)
    {
        double count = CanvasPipelines() - before;
        double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        GD.Print($"{stage}: {count} new Canvas pipelines in {milliseconds:F2} ms.");
        if (count != expected)
            throw new InvalidOperationException($"{stage} prepared {count} Canvas pipelines, expected {expected}.");
    }
}
