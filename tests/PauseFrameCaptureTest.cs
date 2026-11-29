using Godot;
using System;
using System.Threading.Tasks;

public partial class PauseFrameCaptureTest : AsyncSceneTest
{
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
        var snapshot = new TaskCompletionSource<PauseFrame>();
        capture.Request(Root, result => snapshot.SetResult(result));
        for (int i = 0; i < 30 && !snapshot.Task.IsCompleted; i++) await Frame();
        if (!snapshot.Task.IsCompleted) throw new InvalidOperationException("The GPU did not publish the pause frame.");
        using var frame = await snapshot.Task;
        scene.Color = half.Color = Colors.Green;
        Root.Disable3D = true;
        await Frame();
        Compare(frame);
        GD.Print("PASS PauseFrameCaptureTest linear color, two-pass fog, independent retained frame");
        Quit();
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
