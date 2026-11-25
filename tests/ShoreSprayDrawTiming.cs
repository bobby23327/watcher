using Godot;
using System;
using System.Threading.Tasks;

internal static class ShoreSprayDrawTiming
{
    private const uint TestLayer = 1u << 16;
    private const int FramesPerBatch = 17;
    private const int WarmupFrames = 10;
    private const int PairedBatches = 4;

    internal static async Task Measure(Camera3D eye, Surf surf, WatchStation station)
    {
        var view = new SubViewport { Size = new(1920, 1080), World3D = eye.GetWorld3D(), Msaa3D = eye.GetViewport().Msaa3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Scaling3DScale = 1 };
        station.AddChild(view);
        var camera = new Camera3D { Fov = eye.Fov, Near = eye.Near, Far = eye.Far, CullMask = TestLayer,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color } };
        view.AddChild(camera);
        camera.GlobalTransform = eye.GlobalTransform;
        uint previous = surf.Layers;
        try
        {
            surf.Layers |= TestLayer;
            RenderingServer.ViewportSetMeasureRenderTime(view.GetViewportRid(), true);
            await ConfirmIsolatedSpray(view, camera);
            await Compare(view, camera);
        }
        finally
        {
            surf.Layers = previous;
            view.QueueFree();
        }
    }

    private static async Task ConfirmIsolatedSpray(SubViewport view, Camera3D camera)
    {
        camera.CullMask = 0;
        for (int i = 0; i < WarmupFrames; i++) await NextFrame(view);
        using var bare = view.GetTexture().GetImage();
        camera.CullMask = TestLayer;
        for (int i = 0; i < WarmupFrames; i++) await NextFrame(view);
        using var spray = view.GetTexture().GetImage();
        int changed = 0;
        for (int y = 0; y < bare.GetHeight(); y += 2)
        for (int x = 0; x < bare.GetWidth(); x += 2)
            if (Mathf.Abs(spray.GetPixel(x, y).Luminance - bare.GetPixel(x, y).Luminance) > 0.005f) changed++;
        if (changed < 10) throw new InvalidOperationException("The isolated timing view is missing its spray layer.");
        GD.Print($"Isolated 1080p spray present at {changed} of the quarter-rate pixel probes.");
    }

    private static async Task Compare(SubViewport view, Camera3D camera)
    {
        double[] off = new double[PairedBatches], on = new double[PairedBatches];
        for (int batch = 0; batch < PairedBatches * 2; batch++)
        {
            bool active = batch % 4 == 1 || batch % 4 == 2;
            camera.CullMask = active ? TestLayer : 0;
            for (int i = 0; i < WarmupFrames; i++) await NextFrame(view);
            (active ? on : off)[batch / 2] = await MedianRenderTime(view);
        }
        Array.Sort(on);
        Array.Sort(off);
        double baseline = 0.5 * (off[1] + off[2]), drawn = 0.5 * (on[1] + on[2]);
        if (baseline <= 0 || drawn <= 0) throw new InvalidOperationException("GPU timestamps unavailable.");
        GD.Print($"Patrol rock spray draw only, {view.Size}, {FramesPerBatch * PairedBatches} samples per mode: " +
            $"hidden {baseline:F3} ms, visible {drawn:F3} ms, median delta {drawn - baseline:F3} ms.");
    }

    private static async Task<double> MedianRenderTime(SubViewport view)
    {
        var samples = new double[FramesPerBatch];
        for (int i = 0; i < samples.Length; i++)
        {
            await NextFrame(view);
            samples[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(view.GetViewportRid());
        }
        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static async Task NextFrame(Node node) =>
        await node.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
