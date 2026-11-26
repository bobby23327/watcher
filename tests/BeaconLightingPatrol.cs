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
    private const float NightFramingBelowLensMeters = 5.0f;
    private const float PastFlashDegrees = 16.0f;
    private const float MinimumNightFlashContrast = 0.07f;
    private const float ReferencePatchScreenHeight = 540.0f;
    private Main _game;
    private Node3D _viewpoints;
    private LighthouseBeacon _beacon;
    private Camera3D _eye;
    private bool _profile;
    private float _patrolRpm;
    private Transform3D _referencePose;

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
        if (!_profile)
            await InspectNightSignal();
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
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = $"{CaptureDirectory}/settings-{OS.GetProcessId()}.cfg";
        Root.AddChild(_game);
        _eye = _game.Player.Lens;
        if (_eye != Root.GetCamera3D())
            throw new InvalidOperationException("The patrol did not start on its player camera.");
        _game.Player.SetControlled(false);
        // Focus changes can re-enable patrol input; the benchmark owns only the player's camera pose.
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _referencePose = _eye.GlobalTransform;
        Root.FocusEntered += RestoreReferencePose;
        Root.FocusExited += RestoreReferencePose;
        _viewpoints = GD.Load<PackedScene>("res://survey/viewpoints.tscn").Instantiate<Node3D>();
        _game.AddChild(_viewpoints);
        _game.Station.Clock.SetProcess(false);
        _game.Station.Ocean.TransitionSeconds = PreviewTransitionSeconds;
        _beacon = (LighthouseBeacon)_game.Station.RequireFixture("lighthouse_beacon");
        _beacon.WeatherTransitionSeconds = PreviewTransitionSeconds;
        _patrolRpm = _beacon.RotationsPerMinute;
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), _profile);
    }

    private void RestoreReferencePose()
    {
        _game.Player.SetControlled(false);
        _eye.GlobalTransform = _referencePose;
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

    private async Task InspectNightSignal()
    {
        var clock = _game.Station.Clock;
        if (clock.SetHour(0) != Error.Ok || clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Cannot stage the midnight bridge approach.");
        var lens = _beacon.GlobalPosition;
        _eye.LookAtFromPosition(BridgeheadEye, lens + Vector3.Down * NightFramingBelowLensMeters, Vector3.Up);
        var heading = lens - BridgeheadEye;
        _beacon.Rotation = _beacon.Rotation with { Y = Mathf.Atan2(heading.X, heading.Z) };
        // Sample the same angular patch of the lantern at both reference resolutions.
        int step = Math.Max(1, Mathf.RoundToInt(Root.Size.Y / ReferencePatchScreenHeight));
        await SettleAndCapture("Bridgehead-Midnight-Flash");
        float lit = LampPatchColor(lens, step).Luminance;
        _beacon.RotateY(Mathf.DegToRad(PastFlashDegrees));
        await SettleAndCapture("Bridgehead-Midnight-Past");
        float past = LampPatchColor(lens, step).Luminance;
        GD.Print($"Midnight bridge lantern, SDR flash {lit:F3}, past {past:F3}.");
        if (lit - past < MinimumNightFlashContrast)
            throw new InvalidOperationException("The rotating night signal cannot be distinguished from the stationary wick.");
        if (clock.SetRateMultiplier(IslandClock.StandardRate) != Error.Ok)
            throw new InvalidOperationException("Cannot resume the patrol environment.");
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
        var aperture = _beacon.GetNode<MeshInstance3D>("%LensAperture").GlobalPosition;
        if (_eye.IsPositionInFrustum(aperture))
            throw new InvalidOperationException("The bridgehead reference must keep the lamp out of frame.");
        var reflectedLamp = aperture with { Y = 2 * pool.GlobalPosition.Y - aperture.Y };
        var lit = LampPatchColor(reflectedLamp);
        _beacon.Powered = false;
        await SettleAndCapture("Bridgehead-Unpowered");
        var unlit = LampPatchColor(reflectedLamp);
        GD.Print($"Bridgehead lamp in puddle, SDR signal on {lit}, off {unlit}.");
        if (lit.R - unlit.R < 0.04f)
            throw new InvalidOperationException("The picture lost the offscreen lamp reflection on the bridgehead.");
        if (_profile)
        {
            _beacon.Powered = true;
            await MeasureRotation("Bridgehead-DeadCalm");
        }
    }

    private Color LampPatchColor(Vector3 lamp, int step = 1)
    {
        var uv = _eye.UnprojectPosition(lamp) / _eye.GetViewport().GetVisibleRect().Size;
        using var frame = SdrReferenceCapture.Read(Root);
        var center = (Vector2I)(uv * frame.GetSize());
        const int radius = 2;
        var sum = Colors.Transparent;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++)
            sum += frame.GetPixel(center.X + x * step, center.Y + y * step);
        return sum / ((2 * radius + 1) * (2 * radius + 1));
    }

    private async Task Visit(string viewpoint, WatchStation.SeaState state, float hour, float azimuth)
    {
        var station = _game.Station;
        if (station.Clock.SetHour(hour) != Error.Ok || station.SetWeather(state) != Error.Ok)
            throw new InvalidOperationException($"Cannot stage {viewpoint} in {state}.");
        var point = _viewpoints.GetNode<ObservationPoint>(new NodePath(viewpoint));
        point.Attach(station);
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
        _referencePose = _eye.GlobalTransform;
        for (int tick = 0; tick < SettleFrames; tick++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_eye != Root.GetCamera3D() || !_eye.GlobalTransform.IsEqualApprox(_referencePose))
            throw new InvalidOperationException($"Player camera moved while staging {label}.");
        SaveCapture(label);
    }

    private async Task ReleasePatrol()
    {
        Root.FocusEntered -= RestoreReferencePose;
        Root.FocusExited -= RestoreReferencePose;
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
