using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using CaptureResult = PauseFrameCapture.Result;

public partial class PauseFrameCaptureTest : AsyncSceneTest
{
    private const int BenchmarkSamples = 40;
    private const int FramesForResourceRetirement = 6;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("PauseFrameCaptureTest needs a Forward+ rendering device.");
        Root.UseHdr2D = true;
        Root.HdrOutputRequested = false;
        var scene = Panel(Colors.Red, Control.LayoutPreset.FullRect);
        var half = Panel(Colors.Blue, Control.LayoutPreset.RightWide);
        half.AnchorLeft = 0.5f;
        await Frame();

        using var capture = new PauseFrameCapture();
        using var frame = await Capture(capture);
        scene.Color = half.Color = Colors.Green;
        Root.Disable3D = true;
        await Frame();
        Compare(frame);
        GD.Print("PASS PauseFrameCaptureTest linear color, two-pass fog, independent retained frame");
        await CheckFailedCaptureReleasesTextures();
        await CheckCancelledCaptureReleasesTextures(capture);
        if (OS.GetCmdlineUserArgs().Contains("--measure")) await MeasurePasses();
        Quit();
    }

    private async Task<PauseFrame> Capture(PauseFrameCapture capture)
    {
        return (await CaptureResultFrom(capture)) switch
        {
            CaptureResult.Captured captured => captured.Frame,
            CaptureResult.Failed failed => throw new InvalidOperationException(failed.Detail),
            _ => throw new InvalidOperationException("The capture returned an unknown result."),
        };
    }

    private async Task<CaptureResult> CaptureResultFrom(PauseFrameCapture capture)
    {
        const int PublicationLimit = 30;
        var snapshot = new TaskCompletionSource<CaptureResult>();
        capture.Request(Root, result => snapshot.SetResult(result));
        for (int i = 0; i < PublicationLimit && !snapshot.Task.IsCompleted; i++) await Frame();
        if (!snapshot.Task.IsCompleted) throw new TimeoutException("The GPU did not publish a pause capture result.");
        return await snapshot.Task;
    }

    private async Task CheckFailedCaptureReleasesTextures()
    {
        using var wrong = await PatrolPauseCaptureFailureTest.CompileWrongBindings();
        using var capture = new PauseFrameCapture();
        PatrolPauseCaptureFailureTest.ReplaceProgram(capture, wrong);
        long before = await TextureBytesAfterRetirement();
        var result = await CaptureResultFrom(capture);
        if (result is not CaptureResult.Failed failed || !failed.Detail.Contains("Capture bindings", StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected a GPU binding failure, received {result}.");
        await RequireTextureBalance(before, "failed capture");
    }

    private async Task CheckCancelledCaptureReleasesTextures(PauseFrameCapture capture)
    {
        long before = await TextureBytesAfterRetirement();
        bool published = false;
        capture.Request(Root, result =>
        {
            if (result is CaptureResult.Captured captured) captured.Frame.Dispose();
            published = true;
        });
        await Frame();
        capture.Cancel();
        await RequireTextureBalance(before, "cancelled capture");
        if (published) throw new InvalidOperationException("A cancelled pause capture reached its caller.");
    }

    private async Task RequireTextureBalance(long before, string operation)
    {
        long after = await TextureBytesAfterRetirement();
        if (after > before) throw new InvalidOperationException($"A {operation} retained {after - before} bytes of GPU textures.");
        GD.Print($"Pause texture bytes for {operation}: {before} before, {after} after.");
    }

    private async Task<long> TextureBytesAfterRetirement()
    {
        for (int i = 0; i < FramesForResourceRetirement; i++) await Frame();
        var completion = new TaskCompletionSource<long>();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            long bytes = checked((long)RenderingServer.GetRenderingDevice().GetMemoryUsage(RenderingDevice.MemoryType.Textures));
            Callable.From(() => completion.SetResult(bytes)).CallDeferred();
        }));
        return await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private async Task MeasurePasses()
    {
        using var capture = new PauseFrameCapture(measurePasses: true);
        var device = RenderingServer.GetRenderingDevice();
        var copy = new ViewportGpuTimestamps(device, PauseFrameCapture.CopyBegin, PauseFrameCapture.BlurBegin);
        var blur = new ViewportGpuTimestamps(device, PauseFrameCapture.BlurBegin, PauseFrameCapture.BlurEnd);
        for (int i = 0; i < BenchmarkSamples; i++)
        {
            using var frame = await Capture(capture);
            for (int j = 0; j < 6; j++)
            {
                await Frame();
                copy.Poll();
                blur.Poll();
            }
        }
        Report("Linear frame copy", copy.Read(BenchmarkSamples));
        Report("Dual Kawase fog", blur.Read(BenchmarkSamples));
    }

    private void Report(string pass, ViewportGpuTimestamps.Stamp[] stamps)
    {
        GD.Print($"{pass} at {Root.GetTexture().GetSize()}, {stamps.Length} GPU samples, P50/P95/P99 {ViewportGpuTimestamps.Describe(stamps)} ms.");
    }

    private ColorRect Panel(Color color, Control.LayoutPreset layout)
    {
        var panel = new ColorRect { Color = color };
        Root.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(layout);
        return panel;
    }

    private void Compare(PauseFrame frame)
    {
        using var sharp = frame.Sharp.GetImage();
        using var mist = frame.Mist.GetImage();
        var center = sharp.GetSize() / 2;
        var left = sharp.GetPixel(center.X / 2, center.Y);
        var right = sharp.GetPixel(center.X + center.X / 2, center.Y);
        var rim = mist.GetPixel(center.X, center.Y);
        if (left.R < 0.9f || right.B < 0.9f || left.G > 0.01f || right.G > 0.01f)
            throw new InvalidOperationException($"The captured colors changed with their source: {left}, {right}.");
        if (rim.R < 0.04f || rim.B < 0.04f)
            throw new InvalidOperationException($"The blurred frame failed to mix the two sides at the rim: {rim}.");
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
