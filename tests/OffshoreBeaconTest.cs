using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreBeaconTest : AsyncSceneTest
{
    private const string Output = "res://.godot/offshore-beacon";
    private static readonly Vector2I NativeSize = new(1920, 1080);
    private Main _game;
    private LighthouseBeacon _lamp;
    private Camera3D _camera;
    private Transform3D _referencePose;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("A graphics device is required.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = NativeSize;
        Root.Unresizable = true;
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Output)) != Error.Ok)
            throw new InvalidOperationException("Cannot create the offshore capture directory.");
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Output + "/fixture.cfg";
        Root.AddChild(_game);
        _lamp = _game.Station.RequireFixture<LighthouseBeacon>(_game.Station.Coast.BeaconFixture);
        _camera = _game.Player.Lens;
        _game.Player.SetControlled(false);
        _referencePose = _camera.GlobalTransform;
        Root.FocusEntered += KeepCameraPose;
        Root.FocusExited += KeepCameraPose;
        _game.Station.Clock.SetHour(0);
        _game.Station.Clock.SetRateMultiplier(0);
        _lamp.RotationsPerMinute = 0;
        _lamp.Rotation = Vector3.Zero;
        await Frames(24);
        await CheckOffshore();
        if (OS.GetCmdlineUserArgs().Contains("--benchmark")) await Benchmark();
        Root.FocusEntered -= KeepCameraPose;
        Root.FocusExited -= KeepCameraPose;
        _game.QueueFree();
        await Frames(8);
        Quit();
    }

    private void KeepCameraPose()
    {
        _game.Player.SetControlled(false);
        _camera.GlobalTransform = _referencePose;
    }

    private void Aim(Vector3 position, Vector3 target)
    {
        _camera.LookAtFromPosition(position, target, Vector3.Up);
        _referencePose = _camera.GlobalTransform;
    }

    private Vector3 PlaceSideView()
    {
        var sample = _lamp.GlobalPosition + Vector3.Forward * 3200f;
        Aim(sample + new Vector3(780,160,200), sample);
        return sample;
    }

    private async Task CheckOffshore()
    {
        PlaceSideView();
        var high = await Capture("high", LighthouseBeacon.BeamQuality.High);
        var economy = await Capture("economy", LighthouseBeacon.BeamQuality.Economy);
        var off = await Capture("off", LighthouseBeacon.BeamQuality.Off);
        _lamp.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        var violet = await Capture("violet", LighthouseBeacon.BeamQuality.High);
        _lamp.Powered = false;
        var dark = await Capture("unpowered", LighthouseBeacon.BeamQuality.High);
        GD.Print($"3.2 km SDR mean, high {high}, economy {economy}, off {off}, violet {violet}, unpowered {dark}.");
        if (high.R-off.R < 0.035f || economy.R-off.R < 0.035f || violet.B-violet.R <= off.B-off.R || dark.R > off.R+0.022f)
            throw new InvalidOperationException("The offshore shaft lost range, tint or power response.");
        _lamp.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Amber;
        _lamp.Powered = true;
        await CheckLensAndStorm(high, off);
        await CheckBlocker();
        await CheckPupil();
        Aim(_lamp.GlobalPosition + new Vector3(190,18,80), _lamp.GlobalPosition + Vector3.Forward*130);
        await Capture("coast-off", LighthouseBeacon.BeamQuality.Off);
        await Capture("coast-high", LighthouseBeacon.BeamQuality.High);
    }

    private async Task CheckLensAndStorm(Color lit, Color baseline)
    {
        _lamp.RotateY(Mathf.Pi / 2);
        var side = await Capture("single-past", LighthouseBeacon.BeamQuality.High);
        _lamp.OffshoreFaces = LighthouseBeacon.LensFaces.Four;
        var four = await Capture("four-faces", LighthouseBeacon.BeamQuality.High);
        _lamp.Rotation = Vector3.Zero;
        _lamp.OffshoreFaces = LighthouseBeacon.LensFaces.Single;
        if (four.R - side.R < 0.035f) throw new InvalidOperationException("The orthogonal lens failed to sweep offshore.");
        _lamp.WeatherTransitionSeconds = 0.04f;
        _lamp.EnvironmentRate = 20;
        _lamp.SetWeather(WatchStation.SeaState.Squall);
        var rain = await Capture("storm-extinction", LighthouseBeacon.BeamQuality.High);
        GD.Print($"Far red, clear {lit.R:F3}, storm {rain.R:F3}, single turned {side.R:F3}, four {four.R:F3}.");
        if (rain.R - baseline.R > 0.35f * (lit.R - baseline.R))
            throw new InvalidOperationException("Rain failed to extinguish the kilometre-scale beam.");
        _lamp.SetWeather(WatchStation.SeaState.BlueHour);
        await Frames(8);
        _lamp.EnvironmentRate = 0;
    }

    private async Task CheckPupil()
    {
        var pupil = _lamp.GetNode<Node3D>("%LensAperture").GlobalPosition;
        Aim(pupil + Vector3.Forward * 42, pupil);
        var off = await Capture("pupil-off", LighthouseBeacon.BeamQuality.Off, new(20,0));
        var on = await Capture("pupil", LighthouseBeacon.BeamQuality.High, new(20,0));
        GD.Print($"Pupil streak at 20 px, SDR red {off.R:F3} -> {on.R:F3}.");
        if (on.R < off.R + 0.01f) throw new InvalidOperationException("The aligned pupil did not produce an HDR streak.");
    }

    private async Task CheckBlocker()
    {
        var blocker = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(6,6,1) } };
        _game.AddChild(blocker);
        blocker.GlobalTransform = _camera.GlobalTransform.TranslatedLocal(Vector3.Forward * 12);
        var lit = await Capture("occluded", LighthouseBeacon.BeamQuality.High);
        var dark = await Capture("occluded-off", LighthouseBeacon.BeamQuality.Off);
        blocker.QueueFree();
        if (Mathf.Abs(lit.R-dark.R) > 0.018f)
            throw new InvalidOperationException($"A foreground blocker leaked offshore light: {lit}, {dark}.");
    }

    private async Task<Color> Capture(string label, LighthouseBeacon.BeamQuality quality, Vector2I offset = default)
    {
        _lamp.OffshoreQuality = quality;
        await Frames(12);
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng(Output.PathJoin(label + ".png")) != Error.Ok) throw new InvalidOperationException(label);
        var center = image.GetSize()/2 + offset;
        var sum = Colors.Transparent;
        for (int y=-4; y<=4; ++y)
            for (int x=-4; x<=4; ++x) sum += image.GetPixelv(center + new Vector2I(x,y));
        return sum/81f;
    }

    private async Task Benchmark()
    {
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        foreach (bool facing in new[] { false, true }) {
            if (facing) Aim(_lamp.GlobalPosition + Vector3.Forward * 420f, _lamp.GlobalPosition);
            else PlaceSideView();
            foreach (var quality in new[] { LighthouseBeacon.BeamQuality.Off, LighthouseBeacon.BeamQuality.High,
                LighthouseBeacon.BeamQuality.Economy, LighthouseBeacon.BeamQuality.Off })
                await Measure(facing, quality);
        }
        _game.Station.Ocean.TransitionSeconds = 0.1f;
        _game.Station.SetWeather(WatchStation.SeaState.Squall);
        _game.Station.Clock.SetRateMultiplier(20);
        _lamp.RotationsPerMinute = 2.2f;
        GD.Print("20x real-clock storm, rotating lens");
        await Frames(90);
        await Measure(true, LighthouseBeacon.BeamQuality.Off);
        await Measure(true, LighthouseBeacon.BeamQuality.High);
    }

    private async Task Measure(bool facing, LighthouseBeacon.BeamQuality quality)
    {
        _lamp.OffshoreQuality = quality;
        await Frames(30);
        if (Root.GetTexture().GetSize() != NativeSize || Root.Scaling3DScale != 1f || Root.Msaa3D != Viewport.Msaa.Msaa2X)
            throw new InvalidOperationException("The benchmark requires a native 1920 × 1080 target with 2× MSAA.");
        double[] gpu = new double[120], wall = new double[gpu.Length];
        long prior = Stopwatch.GetTimestamp();
        for (int i=0; i<gpu.Length; i++) {
            await Frames(1);
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(prior,now).TotalMilliseconds;
            prior = now;
            gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid());
        }
        Array.Sort(gpu);
        Array.Sort(wall);
        GD.Print($"OFFSHORE {Root.Size} {Root.Msaa3D} facing={facing} {quality}: GPU median {gpu[59]:F3} / P99 {gpu[118]:F3}, frame P99 {wall[118]:F3} ms");
    }

    private async Task Frames(int count)
    {
        for (int i=0; i<count; ++i)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
