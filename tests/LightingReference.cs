using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class LightingReference : AsyncSceneTest
{
    public static readonly PackedScene Survey = GD.Load<PackedScene>("res://survey/island_survey.tscn");
    public const string Output = "user://lighting-reference";
    public static readonly Vector2I Hd = new Vector2I(1920, 1080);
    public const int WarmupFrames = 90;
    public const int BenchmarkSeconds = 30;
    public const float UsecPerSecond = 1000000.0f;
    private Survey _survey;
    private WatchStation _station;
    private LighthouseBeacon _beacon;

    protected override async Task RunTest()
    {
        if (DisplayServer.GetName() == "headless")
        {
            GD.PushError("Lighting references require a graphics device.");
            Quit((int)Error.Unavailable);
            return;
        }
        await ShootReferences();
    }

    private async Task ShootReferences()
    {
        Root.HdrOutputRequested = false;
        Root.Size = Hd;
        var status = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Output));
        if (status != Error.Ok)
        {
            Quit((int)status);
            return;
        }
        PrepareSurvey();
        await Capture("noon", 12.0f, true);
        await Capture("dusk", 17.1f, true);
        await Capture("midnight", 0.0f, false);
        _survey.Rig.Frame(_survey.GetNode<ObservationPoint>("Viewpoints/OpenWater"));
        await Capture("dusk_water", 17.1f, true);
        await SaveValueStudy();
        _station.SetWeather(WatchStation.SeaState.Squall);
        await ToSignal(CreateTimer(_station.Ocean.TransitionSeconds + 0.5f), SceneTreeTimer.SignalName.Timeout);
        await Capture("squall", 0.0f, true);
        await CaptureOptionalViews();
        GD.Print("References saved to ", ProjectSettings.GlobalizePath(Output));
        Quit();
    }

    private void PrepareSurvey()
    {
        _survey = Survey.Instantiate<global::Survey>();
        Root.AddChild(_survey);
        _station = _survey.Station;
        _beacon = (LighthouseBeacon)_station.RequireFixture("lighthouse_beacon");
        _station.Clock.SetProcess(false);
        _survey.Display.Hide();
    }

    private async Task CaptureOptionalViews()
    {
        if (OS.GetCmdlineUserArgs().Contains("--benchmark"))
        {
            await Benchmark();
        }
        if (OS.GetCmdlineUserArgs().Contains("--materials"))
        {
            _station.SetWeather(WatchStation.SeaState.BlueHour);
            await ToSignal(CreateTimer(_station.Ocean.TransitionSeconds + 0.5f), SceneTreeTimer.SignalName.Timeout);
            await MaterialViews();
        }
    }

    private async Task Capture(string label, float hour, bool powered)
    {
        var status = _station.Clock.SetHour(hour);
        if (status != Error.Ok)
            throw new InvalidOperationException($"Cannot set island time to {hour} for {label} ({status}).");
        _beacon.Powered = powered;
        var rpm = _beacon.RotationsPerMinute;
        _beacon.RotationsPerMinute = 0.0f;
        _beacon.Rotation = _beacon.Rotation with { Y = label is "squall" or "dusk_water" ? 0.42f : -1.15f };
        for (int tick = 0; tick < WarmupFrames; tick++)
        {
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        _beacon.RotationsPerMinute = rpm;
        using var frame = SdrReferenceCapture.Read(Root);
        if (frame.GetSize() != Hd)
            throw new InvalidOperationException("Reference frame must be native 1080p.");
        if (label == "dusk_water")
        {
            ReportValues(frame);
        }
        var target = Output.PathJoin(label + ".png");
        status = frame.SavePng(target);
        if (status != Error.Ok)
            throw new InvalidOperationException("Could not save " + target);
    }

    private void ReportValues(Image frame)
    {
        var sea = ValuePercentile(frame, new Rect2(0.26f, 0.76f, 0.6f, 0.17f), 0.5f);
        var cliff = ValuePercentile(frame, new Rect2(0.4f, 0.43f, 0.26f, 0.26f), 0.5f);
        var mist = ValuePercentile(frame, new Rect2(0.77f, 0.585f, 0.22f, 0.022f), 0.5f);
        var lens = ValuePercentile(frame, new Rect2(0.506f, 0.182f, 0.029f, 0.04f), 0.99f);
        GD.Print(string.Format("Dusk display values (percent): sea {0:F1}, cliff {1:F1}, haze {2:F1}, lamp {3:F1}", sea, cliff, mist, lens));
    }

    private float ValuePercentile(Image frame, Rect2 area, float fraction)
    {
        var values = new List<float>();
        var start = (Vector2I)(area.Position * (Vector2)frame.GetSize());
        var end = (Vector2I)(area.End * (Vector2)frame.GetSize());
        for (int y = start.Y; y < end.Y; y += 2)
        {
            for (int x = start.X; x < end.X; x += 2)
            {
                values.Add(frame.GetPixel(x, y).Luminance);
            }
        }
        values.Sort();
        return values[Mathf.FloorToInt(fraction * (values.Count - 1))] * 100.0f;
    }

    private async Task SaveValueStudy()
    {
        _survey.SetValueStudy(true);
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = SdrReferenceCapture.Read(Root);
        var status = frame.SavePng(Output.PathJoin("dusk_values.png"));
        if (status != Error.Ok)
            throw new InvalidOperationException("Could not save grayscale reference.");
        _survey.SetValueStudy(false);
    }

    private async Task MaterialViews()
    {
        foreach (var stop in new Godot.Collections.Array<string> { "LanternApproach", "AcousticStation", "Generator", "WatchOffice", "Mooring" })
        {
            _survey.Rig.Frame(_survey.GetNode<Node3D>("Viewpoints").GetNode<ObservationPoint>(new NodePath(stop)));
            await Capture(stop, 14.0f, true);
        }
    }

    private async Task Benchmark()
    {
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        var gpuTimes = new List<double>();
        var frames = new List<double>();
        var start = Time.GetTicksUsec();
        var previous = start;
        while (Time.GetTicksUsec() - start < BenchmarkSeconds * UsecPerSecond)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = Time.GetTicksUsec();
            frames.Add((float)(now - previous) / 1000.0f);
            gpuTimes.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()));
            previous = now;
        }
        frames.Sort();
        gpuTimes.Sort();
        var fps = frames.Count * UsecPerSecond / (previous - start);
        var p95 = frames[Mathf.FloorToInt(0.95f * (frames.Count - 1))];
        GD.Print(string.Format("GPU {0}; {1}; {2} frames; mean {3:F1} FPS; p95 {4:F2} ms; GPU p95 {5:F2} ms", RenderingServer.GetVideoAdapterName(), Root.Size, frames.Count, fps, p95, gpuTimes[Mathf.FloorToInt(0.95f * (gpuTimes.Count - 1))]));
    }
}
