using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class OceanHillReplay
{
    private async Task CaptureRidges(HillRoute route)
    {
        await SettleAt(route.Crest, route.Forward);
        Clock.RestoreVoyageClock(8.75, WavePhase);
        Sea.RestoreVoyageWaveTime(WavePhase);
        Voyage.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        var camera = new Camera3D { Near = Eye.Near, Far = Eye.Far, Fov = 58f, CullMask = Eye.CullMask,
            Compositor = Eye.Compositor, Attributes = Eye.Attributes, Environment = Eye.Environment };
        Root.AddChild(camera);
        camera.MakeCurrent();
        var middle = (route.Start + route.Crest) * 0.5f;
        var across = route.Forward.Orthogonal();
        var photos = new List<object>();
        await RidgeView(camera, "beam", middle + across * 145f - route.Forward * 32f, 24f, middle, 0.4f, photos);
        await RidgeView(camera, "shoulder", middle - across * 90f - route.Forward * 9f, 13f, middle, 1f, photos);
        var rim = route.Start + across * 33f - route.Forward * 18f;
        await RidgeView(camera, "trough", rim, Sea.SampleVoyageHeight(Local(rim)) + 4f, route.Crest, route.crest_m, photos);
        SetView(OceanHillView.Full);
        Write("ridges", new { island_hour = Clock.Hour, wave_seconds = Sea.VoyageWaveSeconds, photos });
        Eye.MakeCurrent();
        camera.QueueFree();
        await Draw();
    }

    private async Task RidgeView(Camera3D eye, string station, Vector2 position, float y, Vector2 target, float targetY,
        List<object> photos)
    {
        Look(eye, position, y, target, targetY);
        foreach (var mode in new[] { OceanHillView.Full, OceanHillView.WavesOnly, OceanHillView.MacroOnly, OceanHillView.Contours })
        {
            SetView(mode);
            await Frames(20);
            string name = $"ridge-{station}-{mode}";
            Picture(name);
            photos.Add(new { file = name, eye = Point(ChartPoint(eye.GlobalPosition)), forward = Point(-eye.GlobalBasis.Z),
                fov = eye.Fov, mode = mode.ToString(), sun = Point(Clock.SunDirection()) });
        }
    }
}
