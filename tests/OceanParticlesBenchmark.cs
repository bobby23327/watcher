using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OceanParticlesBenchmark : AsyncSceneTest
{
    public static readonly PackedScene World = GD.Load<PackedScene>("res://world/watch_station.tscn");
    public static readonly Vector2I FrameSize = new Vector2I(1920, 1080);
    public const int WarmupFrames = 160;
    public const int MeasureFrames = 300;
    public const int TestFps = 60;
    public const float UsecPerMs = 1000.0f;
    public const int AudioDrainMs = 180;
    private WatchStation _world;
    private Camera3D _observer = new Camera3D();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            GD.PushError("Particle timing requires a graphics device.");
            _observer.Free();
            Quit(1);
            return;
        }
        SetUpObserver();
        var sea = _world.GetNode<Ocean>("Weather/Sea");
        var particlesOn = !OS.GetCmdlineUserArgs().Contains("--without-particles");
        sea.GetNode<WaveParticles>("WaveParticles").Strength = particlesOn ? 1.0f : 0.0f;
        sea.SetSheltered(!particlesOn);
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        var transitionFrames = Mathf.CeilToInt(_world.Ocean.TransitionSeconds * TestFps);
        for (int frame = 0; frame < transitionFrames + WarmupFrames; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        await Measure(particlesOn);
        await ReleaseStation();
        Quit();
    }

    private void SetUpObserver()
    {
        Root.Size = FrameSize;
        _world = World.Instantiate<WatchStation>();
        _world.InitialWeather = WatchStation.SeaState.Squall;
        Root.AddChild(_world);
        Root.AddChild(_observer);
        _observer.MakeCurrent();
        _observer.Fov = 57.0f;
        _observer.LookAtFromPosition(new Vector3(-68, 4.9f, 20), new Vector3(-8, 7.5f, 0));
    }

    private async Task ReleaseStation()
    {
        foreach (AudioStreamPlayer3D player in _world.FindChildren("*", "AudioStreamPlayer3D", true, false))
        {
            player.Stop();
        }
        foreach (AudioStreamPlayer player in _world.FindChildren("*", "AudioStreamPlayer", true, false))
        {
            player.Stop();
        }
        _world.QueueFree();
        // Audio drains on its own clock even when the benchmark advances simulation at a fixed FPS.
        var deadline = Time.GetTicksMsec() + AudioDrainMs;
        while (Time.GetTicksMsec() < deadline)
        {
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task Measure(bool particlesOn)
    {
        var wallMs = new List<double>();
        var viewportGpuMs = new List<double>();
        var start = Time.GetTicksUsec();
        var previous = start;
        for (int frame = 0; frame < MeasureFrames; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = Time.GetTicksUsec();
            wallMs.Add((now - previous) / UsecPerMs);
            viewportGpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()));
            previous = now;
        }
        wallMs.Sort();
        viewportGpuMs.Sort();
        var mean = (previous - start) / (UsecPerMs * MeasureFrames);
        GD.Print(string.Format("particles={0} device={1} size={2} samples={3} frame_mean_ms={4:F2} frame_p95_ms={5:F2} main_gpu_median_ms={6:F2}", particlesOn, RenderingServer.GetVideoAdapterName(), Root.Size, MeasureFrames, mean, wallMs[Mathf.CeilToInt(0.95f * MeasureFrames) - 1], viewportGpuMs[MeasureFrames >> 1]));
    }
}
