using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class BeaconLightingPatrol : AsyncSceneTest
{
    private const string CaptureDirectory = "res://.godot/beacon-patrol";
    private const float DuskHour = 17.1f;
    private const float PreviewTransitionSeconds = 0.15f;
    private const int SettleFrames = 90;
    private const int ProfileSeconds = 30;
    private const int AudioDrainMs = 200;
    private static readonly Vector3 SouthStairEye = new(0.80f, 23.62f, 7.40f);
    private static readonly Vector3 BridgeheadEye = new(-40.86925f, 17.62115f, 33.04131f);
    private const float BridgeheadFov = 38.0f;
    private const float BridgeheadHour = 17.3f;
    private Main _game;
    private LighthouseBeacon _beacon;
    private Camera3D _eye;
    private bool _profile;
    private float _patrolRpm;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The patrol reference requires a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        _profile = OS.GetCmdlineUserArgs().Contains("--benchmark");
        var status = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(CaptureDirectory));
        if (status != Error.Ok)
            throw new InvalidOperationException($"Cannot create patrol capture directory: {status}.");
        LoadPatrol();
        VerifyPatrolLighting();
        await Visit("LensChamber", WatchStation.SeaState.Squall, 0.0f, 0.0f);
        await Visit("OpenWater", WatchStation.SeaState.Squall, DuskHour, 1.3f);
        await Visit("OpenWater", WatchStation.SeaState.DeadCalm, DuskHour, 1.3f);
        // Hold a rain-filled basin at the same level for the powered and unpowered HDR references.
        var surfaces = _game.Station.GetNode<SurfaceRain>("SurfaceRain");
        surfaces.SetProcess(false);
        surfaces.Advance(_game.Station.Ocean.StormWeather.Read(), 60f);
        surfaces.Advance(_game.Station.Ocean.CalmWeather.Read(), 0.125f);
        await InspectPuddle("LighthouseSite/PorchPuddle", SouthStairEye, "SouthStair-DeadCalm");
        await InspectBridgehead();
        await ReleasePatrol();
        Quit();
    }

    private void LoadPatrol()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(_game);
        _eye = _game.Player.Lens;
        if (_eye != Root.GetCamera3D())
            throw new InvalidOperationException("The patrol did not start on its player camera.");
        _game.Player.SetControlled(false);
        // Focus changes can re-enable patrol input; the benchmark owns only the player's camera pose.
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _game.Display.Hide();
        _game.Station.Clock.SetProcess(false);
        _game.Station.Ocean.TransitionSeconds = PreviewTransitionSeconds;
        _beacon = (LighthouseBeacon)_game.Station.RequireFixture("lighthouse_beacon");
        _beacon.WeatherTransitionSeconds = PreviewTransitionSeconds;
        _patrolRpm = _beacon.RotationsPerMinute;
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), _profile);
    }

    private void VerifyPatrolLighting()
    {
        var air = _game.Station.GetNode<WorldEnvironment>("Weather/MaritimeAir").Environment;
        if (!air.VolumetricFogEnabled || !air.GlowEnabled || !air.SsrEnabled || !Root.UseHdr2D)
            throw new InvalidOperationException("Patrol lighting lost volumetric fog, glow, wet reflections or linear output.");
        foreach (var region in new[] { "ColumnarCliffs", "LanternChamber" })
        {
            var volume = _game.Station.GetNode<VoxelGI>("BeaconBounce/" + region);
            if (volume.Data == null || !volume.IsVisibleInTree())
                throw new InvalidOperationException($"Patrol has no active baked GI data for {region}.");
        }
    }

    private async Task InspectPuddle(string path, Vector3 eyePosition, string label)
    {
        var puddle = _game.Station.GetNode<MeshInstance3D>(path);
        _eye.LookAtFromPosition(eyePosition, puddle.GlobalPosition, Vector3.Up);
        await SettleAndCapture(label);
        var mirror = puddle.GetNode<SubViewport>("PlanarReflection");
        if (mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled)
            throw new InvalidOperationException($"{path} did not capture the offscreen lantern.");
    }

    private async Task InspectBridgehead()
    {
        if (_game.Station.Clock.SetHour(BridgeheadHour) != Error.Ok)
            throw new InvalidOperationException("Cannot stage bridgehead dusk.");
        var pool = _game.Station.GetNode<Node3D>("OuterLandingPuddle");
        var heading = _beacon.GlobalPosition - pool.GlobalPosition;
        _beacon.RotationsPerMinute = 0.0f;
        _beacon.Rotation = _beacon.Rotation with { Y = Mathf.Atan2(heading.X, heading.Z) };
        _eye.Fov = BridgeheadFov;
        await InspectPuddle("OuterLandingPuddle", BridgeheadEye, "Bridgehead-DeadCalm");
        if (_eye.IsPositionInFrustum(_beacon.GlobalPosition))
            throw new InvalidOperationException("The bridgehead reference must keep the lamp out of frame.");
        var reflectedLamp = _beacon.GlobalPosition with { Y = 2 * pool.GlobalPosition.Y - _beacon.GlobalPosition.Y };
        var lit = ReflectedLampColor(reflectedLamp);
        _beacon.Powered = false;
        await SettleAndCapture("Bridgehead-Unpowered");
        var unlit = ReflectedLampColor(reflectedLamp);
        GD.Print($"Bridgehead lamp in puddle, SDR signal on {lit}, off {unlit}.");
        if (lit.R - unlit.R < 0.04f)
            throw new InvalidOperationException("The picture lost the offscreen lamp reflection on the bridgehead.");
        if (_profile)
        {
            _beacon.Powered = true;
            await MeasureRotation("Bridgehead-DeadCalm");
        }
    }

    private Color ReflectedLampColor(Vector3 reflectedLamp)
    {
        var uv = _eye.UnprojectPosition(reflectedLamp) / _eye.GetViewport().GetVisibleRect().Size;
        using var frame = SdrReferenceCapture.Read(Root);
        var center = (Vector2I)(uv * frame.GetSize());
        const int radius = 2;
        var sum = Colors.Transparent;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++)
            sum += frame.GetPixel(center.X + x, center.Y + y);
        return sum / ((2 * radius + 1) * (2 * radius + 1));
    }

    private async Task Visit(string viewpoint, WatchStation.SeaState state, float hour, float azimuth)
    {
        var station = _game.Station;
        if (station.Clock.SetHour(hour) != Error.Ok || station.SetWeather(state) != Error.Ok)
            throw new InvalidOperationException($"Cannot stage {viewpoint} in {state}.");
        var point = _game.GetNode<ObservationPoint>("Viewpoints/" + viewpoint);
        _eye.Fov = point.FieldOfView;
        _eye.LookAtFromPosition(point.EyePosition(), point.TargetPosition(), Vector3.Up);
        _beacon.RotationsPerMinute = 0.0f;
        _beacon.Rotation = _beacon.Rotation with { Y = azimuth };
        var label = $"{viewpoint}-{state}";
        await SettleAndCapture(label);
        if (_profile)
            await MeasureRotation(label);
    }

    private async Task SettleAndCapture(string label)
    {
        var pose = _eye.GlobalTransform;
        for (int tick = 0; tick < SettleFrames; tick++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_eye != Root.GetCamera3D() || !_eye.GlobalTransform.IsEqualApprox(pose))
            throw new InvalidOperationException($"Player camera moved while staging {label}.");
        SaveCapture(label);
    }

    private async Task ReleasePatrol()
    {
        foreach (var node in _game.FindChildren("*", "AudioStreamPlayer3D", true, false))
            ((AudioStreamPlayer3D)node).Stop();
        foreach (var node in _game.FindChildren("*", "AudioStreamPlayer", true, false))
            ((AudioStreamPlayer)node).Stop();
        _game.QueueFree();
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < AudioDrainMs)
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
    }

    private void SaveCapture(string label)
    {
        using var frame = SdrReferenceCapture.Read(Root);
        var path = CaptureDirectory.PathJoin(label + ".png");
        var result = frame.SavePng(path);
        if (result != Error.Ok)
            throw new InvalidOperationException($"Saving {path} failed: {result}.");
        GD.Print($"Patrol reference {label} at {frame.GetSize()}");
    }

    private async Task MeasureRotation(string label)
    {
        _beacon.RotationsPerMinute = _patrolRpm;
        var frameTimes = new List<double>();
        var gpuTimes = new List<double>();
        var timer = Stopwatch.StartNew();
        var lastFrame = timer.Elapsed;
        while (timer.Elapsed.TotalSeconds < ProfileSeconds)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var current = timer.Elapsed;
            frameTimes.Add((current - lastFrame).TotalMilliseconds);
            gpuTimes.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()));
            lastFrame = current;
        }
        frameTimes.Sort();
        gpuTimes.Sort();
        GD.Print($"{label} ({RenderingServer.GetVideoAdapterName()}, {Root.Size}, {frameTimes.Count} frames): " +
                 $"frame p50={Percentile(frameTimes, 0.50):F2}, p95={Percentile(frameTimes, 0.95):F2}, " +
                 $"p99={Percentile(frameTimes, 0.99):F2} ms, main GPU p95={Percentile(gpuTimes, 0.95):F2} ms");
    }

    private static double Percentile(List<double> samples, double fraction)
    {
        return samples[(int)Math.Ceiling(samples.Count * fraction) - 1];
    }
}
