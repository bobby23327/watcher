using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

internal static class ShoreSprayDrawTiming
{
    private const uint TestLayer = 1u << 16;
    private const int FramesPerBatch = 17;

    internal static async Task Measure(string name, Camera3D eye, Surf surf, WatchStation station)
    {
        var view = new SubViewport { Size = new(1920, 1080), World3D = eye.GetWorld3D(), Msaa3D = eye.GetViewport().Msaa3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Scaling3DScale = 1 };
        station.AddChild(view);
        var camera = new Camera3D { Fov = eye.Fov, Near = eye.Near, Far = eye.Far, CullMask = TestLayer,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color } };
        view.AddChild(camera);
        camera.GlobalTransform = eye.GlobalTransform;
        var crest = station.GetNode<Spindrift>("Weather/Sea/Spindrift");
        GeometryInstance3D[] water = [surf, crest, station.GetNode<RainSplashes>("SurfaceRain/Splashes")];
        var previous = water.Select(instance => instance.Layers).ToArray();
        for (int i = 0; i < water.Length; i++) water[i].Layers |= TestLayer;
        double speed = crest.SpeedScale;
        crest.SpeedScale = 0;
        RenderingServer.ViewportSetMeasureRenderTime(view.GetViewportRid(), true);
        await Compare(name, view, camera);
        crest.SpeedScale = speed;
        for (int i = 0; i < water.Length; i++) water[i].Layers = previous[i];
        view.QueueFree();
    }

    private static async Task Compare(string name, SubViewport view, Camera3D camera)
    {
        double[] off = new double[4], on = new double[4];
        for (int batch = 0; batch < 8; batch++)
        {
            bool active = batch % 4 == 1 || batch % 4 == 2;
            camera.CullMask = active ? TestLayer : 0;
            for (int i = 0; i < 10; i++) await NextFrame(view);
            double[] samples = new double[FramesPerBatch];
            for (int i = 0; i < samples.Length; i++)
            {
                await NextFrame(view);
                samples[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(view.GetViewportRid());
            }
            Array.Sort(samples);
            (active ? on : off)[batch / 2] = samples[samples.Length / 2];
        }
        Array.Sort(on);
        Array.Sort(off);
        double baseline = 0.5 * (off[1] + off[2]), drawn = 0.5 * (on[1] + on[2]);
        if (baseline <= 0 || drawn <= 0) throw new InvalidOperationException("GPU timestamps unavailable.");
        GD.Print($"{name} spray-only viewport {view.Size}: off {baseline:F3} ms, on {drawn:F3} ms, delta {drawn - baseline:F3} ms.");
    }

    private static async Task NextFrame(Node node) =>
        await node.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
