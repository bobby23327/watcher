using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class SwellShelterPerformance : AsyncSceneTest
{
    private enum Load { Static, ChangingWaterline }
    private const int WarmupFrames = 120;
    private const int SampleFrames = 360;
    private const int TidePeriodFrames = 150;
    private const float RiseSwingM = 14;
    private const float MicrosecondsPerMillisecond = 1000;
    private static readonly Vector2I WindowSize = new(1280, 720);
    private static readonly Vector3 BreakwaterEye = new(-60f, 24f, -46f);
    private static readonly Vector3 BreakwaterTarget = new(-112f, 16f, -93f);
    private static readonly Transform3D BreakwaterPose = new(Basis.LookingAt(BreakwaterTarget - BreakwaterEye), BreakwaterEye);
    private Main _game;
    private Ocean _sea;
    private Camera3D _observer;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wave shelter profiling requires a graphics device.");
        try
        {
            SetUpPatrol();
            GD.Print($"Shelter timing: {RenderingServer.GetVideoAdapterName()}, {Root.Size}, 3D scale {Root.Scaling3DScale}, MSAA {Root.Msaa3D}.");
            await Measure(Load.Static);
            await Measure(Load.ChangingWaterline);
        }
        finally { await ReleasePatrol(); }
        Quit();
    }

    private async Task ReleasePatrol()
    {
        if (!IsInstanceValid(_game)) return;
        await ToSignal(this, SignalName.ProcessFrame);
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), false);
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        ulong deadline = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < deadline) await ToSignal(this, SignalName.ProcessFrame);
    }

    private void SetUpPatrol()
    {
        using var packed = GD.Load<PackedScene>("res://game/main.tscn")
            ?? throw new InvalidOperationException("Wave shelter profiling requires the main patrol scene.");
        _game = packed.Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.EnableVoyage = false;
        Root.AddChild(_game);
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = WindowSize;
        Root.Scaling3DScale = 1;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var station = _game.Station;
        station.Ocean.SelectPreset(WeatherPreset.SeaBreeze);
        _sea = station.GetNode<Ocean>("Weather/Sea");
        _game.Player.SetControlled(false, false);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        AttachObserver(_game.Player.Lens);
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
    }

    private void AttachObserver(Camera3D lens)
    {
        // The player rig applies storm and movement offsets even when its input is disabled.
        _observer = new Camera3D
        {
            Projection = lens.Projection, Fov = lens.Fov, Size = lens.Size, Near = lens.Near, Far = lens.Far,
            FrustumOffset = lens.FrustumOffset, KeepAspect = lens.KeepAspect, CullMask = lens.CullMask,
            Attributes = lens.Attributes, Environment = lens.Environment, Compositor = lens.Compositor,
            TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
        };
        _game.AddChild(_observer);
        _observer.GlobalTransform = BreakwaterPose;
        _observer.MakeCurrent();
    }

    private async Task Measure(Load load)
    {
        var timings = new Timings();
        float startingRise = _sea.OffshoreRiseMeters;
        ulong previous = Time.GetTicksUsec();
        for (int i = -WarmupFrames; i < SampleFrames; i++)
        {
            long prior = _sea.ShelterPublicationCount;
            ulong inputStart = Time.GetTicksUsec();
            if (load == Load.ChangingWaterline)
                _sea.SetOffshoreRise(startingRise + RiseSwingM * Mathf.Sin(Mathf.Tau * i / TidePeriodFrames));
            double setter = (Time.GetTicksUsec() - inputStart) / MicrosecondsPerMillisecond;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ulong now = Time.GetTicksUsec();
            if (Root.GetCamera3D() != _observer || !_observer.GetCameraTransform().IsEqualApprox(BreakwaterPose))
                throw new InvalidOperationException($"The benchmark camera left the breakwater view: {_observer.GetCameraTransform()}.");
            if (i >= 0) timings.Record((now - previous) / MicrosecondsPerMillisecond, setter,
                RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()), _sea.ShelterPublicationCount - prior);
            previous = now;
        }
        timings.Report(load);
    }

    private sealed class Timings
    {
        private readonly List<double> _wall = new(SampleFrames);
        private readonly List<double> _gpu = new(SampleFrames);
        private readonly List<double> _input = new(SampleFrames);
        private readonly List<double> _uploadFrames = new();
        private long _updates;

        public void Record(double duration, double input, double gpu, long publications)
        {
            _wall.Add(duration);
            _gpu.Add(gpu);
            _input.Add(input);
            if (publications > 0) _uploadFrames.Add(duration);
            _updates += publications;
        }

        public void Report(Load load)
        {
            GD.Print($"{load} n={_wall.Count} publications={_updates} publishedFrames={_uploadFrames.Count}; " +
                $"P50/P95/max ms frame={Percentiles(_wall)} viewportGPU={Percentiles(_gpu)}");
            if (_uploadFrames.Count > 0) GD.Print($"Publication frame wall P50/P95/max ms={Percentiles(_uploadFrames)}");
            if (load != Load.ChangingWaterline) return;
            GD.Print($"Water-level setter P50/P95/max ms={Percentiles(_input)}");
            if (_updates == 0) throw new InvalidOperationException("The changing-waterline run published no shelter snapshots.");
        }
    }

    internal static string Percentiles(List<double> samples)
    {
        samples.Sort();
        double At(double percentile) => samples[(int)Math.Ceiling(samples.Count * percentile) - 1];
        return $"{At(0.5):F3}/{At(0.95):F3}/{samples[^1]:F3}";
    }
}
