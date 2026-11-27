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
    private const float EyeAboveTerrace = 1.58f;
    private const float OffshoreSignalDistance = 490f;
    private const float SignalWatchFov = 10f;
    private const float TerraceFov = 38.0f;
    private const float TerraceHour = 17.3f;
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
        var porch = _game.Station.GetNode<Node3D>("LighthouseSite/PorchPuddle");
        await InspectPuddle("LighthouseSite/PorchPuddle", ReflectionEye(porch, _beacon.GlobalPosition), "SummitPorch-DeadCalm");
        await InspectTerrace();
        await ReleasePatrol();
        Quit();
    }

    private void LoadPatrol()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = $"{CaptureDirectory}/settings-{OS.GetProcessId()}.cfg";
        Root.AddChild(_game);
        _eye = _game.Player.Lens;
        if (_eye != Root.GetCamera3D())
            throw new InvalidOperationException("The patrol did not start on its player camera.");
        _game.Player.SetControlled(false);
        // The voyage arrival would otherwise reposition the player lens after the reference camera is staged.
        _game.Voyage.SetPhysicsProcess(false);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _referencePose = _eye.GlobalTransform;
        _viewpoints = GD.Load<PackedScene>("res://survey/viewpoints.tscn").Instantiate<Node3D>();
        _game.AddChild(_viewpoints);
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
        foreach (var region in new[] { "SummitShoulder", "LanternChamber" })
        {
            var volume = _game.Station.GetNode<VoxelGI>("LighthouseSite/" + region);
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
            throw new InvalidOperationException("Cannot stage the midnight seaward approach.");
        var lens = _beacon.GlobalPosition;
        var surveyEye = ((WindowStationIsland)_game.Station.Coast.Island).Layout["sea_eye"].AsVector3();
        var approach = (surveyEye - lens) with { Y = 0 };
        var eye = (lens + approach.Normalized() * OffshoreSignalDistance) with { Y = surveyEye.Y };
        _eye.Fov = SignalWatchFov;
        _eye.LookAtFromPosition(eye, lens + Vector3.Down * NightFramingBelowLensMeters, Vector3.Up);
        AimAt(eye);
        // Sample the same angular patch of the lantern at both reference resolutions.
        int step = Math.Max(1, Mathf.RoundToInt(Root.Size.Y / ReferencePatchScreenHeight));
        await SettleAndCapture("SeawardApproach-Midnight-Flash");
        float lit = LampPatchColor(lens, step).Luminance;
        _beacon.RotateY(Mathf.DegToRad(PastFlashDegrees));
        await SettleAndCapture("SeawardApproach-Midnight-Past");
        float past = LampPatchColor(lens, step).Luminance;
        GD.Print($"Midnight seaward approach, SDR flash {lit:F3}, past {past:F3}.");
        if (lit - past < MinimumNightFlashContrast)
            throw new InvalidOperationException("The rotating night signal cannot be distinguished from the stationary wick.");
        if (clock.SetRateMultiplier(IslandClock.StandardRate) != Error.Ok)
            throw new InvalidOperationException("Cannot resume the patrol environment.");
    }

    private async Task InspectTerrace()
    {
        if (_game.Station.Clock.SetHour(TerraceHour) != Error.Ok)
            throw new InvalidOperationException("Cannot stage the observation terrace at dusk.");
        var pool = _game.Station.GetNode<Node3D>("OuterLandingPuddle");
        var mast = _game.Station.GetNode<Node3D>("Instruments/CalibrationNeedle");
        var head = mast.GetNode<Node3D>("CalibrationHead").GlobalPosition;
        _eye.Fov = TerraceFov;
        await InspectPuddle("OuterLandingPuddle", ReflectionEye(pool, head), "ObservationTerrace-DeadCalm");
        if (_eye.IsPositionInFrustum(head))
            throw new InvalidOperationException("The observation reference must keep the mast head outside the main camera.");
        await CompareMastReflection(pool, mast);
        if (_profile) await MeasureRotation("ObservationTerrace-DeadCalm");
    }

    private async Task CompareMastReflection(Node3D pool, Node3D mast)
    {
        Paused = true;
        var mirror = pool.GetNode<SubViewport>("PlanarReflection");
        using var direct = SdrReferenceCapture.Read(Root);
        using var reflected = mirror.GetTexture().GetImage();
        mast.Hide();
        await SettleAndCapture("ObservationTerrace-WithoutMast");
        using var empty = mirror.GetTexture().GetImage();
        using var reference = SdrReferenceCapture.Read(Root);
        var center = (Vector2I)(_eye.UnprojectPosition(pool.GlobalPosition) / Root.GetVisibleRect().Size * direct.GetSize());
        float sceneChange = PeakPatchShift(direct, reference, center, 34);
        float mirrorChange = PeakPatchShift(reflected, empty, reflected.GetSize() / 2, reflected.GetWidth() / 3);
        mast.Show();
        Paused = false;
        GD.Print($"Observation terrace offscreen mast: reflection buffer {mirrorChange:F5}, patrol image {sceneChange:F5}.");
        if (mirrorChange < 0.01f || sceneChange < 0.004f)
            throw new InvalidOperationException("The mast must be visible through the working terrace reflection.");
    }

    private static float PeakPatchShift(Image first, Image second, Vector2I center, int radius)
    {
        float peak = 0;
        for (int x = center.X - radius; x < center.X + radius; x++)
        for (int y = center.Y - radius; y < center.Y + radius; y++)
        {
            var shift = first.GetPixel(x, y) - second.GetPixel(x, y);
            peak = Mathf.Max(peak, Mathf.Max(Mathf.Abs(shift.R), Mathf.Max(Mathf.Abs(shift.G), Mathf.Abs(shift.B))));
        }
        return peak;
    }

    private static Vector3 ReflectionEye(Node3D pool, Vector3 subject)
    {
        var offset = pool.GlobalPosition - subject;
        return pool.GlobalPosition + new Vector3(offset.X, -offset.Y, offset.Z) * (EyeAboveTerrace / -offset.Y);
    }

    private void AimAt(Vector3 observer)
    {
        var local = _beacon.GetParentNode3D().ToLocal(observer);
        var heading = _beacon.Position - local;
        _beacon.Rotation = _beacon.Rotation with { Y = Mathf.Atan2(heading.X, heading.Z) };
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
