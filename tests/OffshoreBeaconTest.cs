using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreBeaconTest : AsyncSceneTest
{
    private const string Output = "res://.godot/offshore-beacon";
    private const float BoatEyeHeight = 3.5f;
    private const ulong CaptureSeed = 47149;
    private const float MinimumStormShaftContrast = 0.02f;
    private const float MinimumShaftTintContrast = 0.06f;
    private const float MaximumNeutralTintFraction = 0.4f;
    private static readonly (float Distance, float Yaw, LighthouseBeacon.BeamQuality Quality)[] SignalViews =
    [
        (1500f, Mathf.Pi, LighthouseBeacon.BeamQuality.High),
        (3200f, 0f, LighthouseBeacon.BeamQuality.High),
        (6500f, 0f, LighthouseBeacon.BeamQuality.Economy),
    ];
    private static readonly Vector2I NativeSize = new(1920, 1080);
    private Main _game;
    private LighthouseBeacon _lamp;
    private Camera3D _camera;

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
        GD.Seed(CaptureSeed);
        OpenPatrol();
        _game.Station.Clock.SetHour(0);
        _game.Station.Clock.SetRateMultiplier(0);
        _lamp.RotationsPerMinute = 0;
        SetBearing(0);
        await Frames(24);
        await CaptureCoast();
        await CheckCloudWallLighting();
        await CheckOffshore();
        await CheckShaftPaint();
        if (OS.GetCmdlineUserArgs().Contains("--benchmark")) await Benchmark();
        await ClosePatrol();
        Quit();
    }

    private async Task ClosePatrol()
    {
        _game.QueueFree();
        await Frames(8);
        _game = null;
        _lamp = null;
        _camera = null;
        // Release native wrappers while the renderer can still service finalizers.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void OpenPatrol()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.VoyageSavePath = ProjectSettings.GlobalizePath($"{Output}/voyage-{Guid.NewGuid():N}.json");
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Output + "/fixture.cfg";
        Root.AddChild(_game);
        _lamp = _game.Station.RequireFixture<LighthouseBeacon>(_game.Station.Coast.BeaconFixture);
        _game.Voyage.SetPlayerActive(false);
        _camera = (Camera3D)_game.Player.Lens.Duplicate();
        _game.AddChild(_camera);
        _camera.MakeCurrent();
    }

    private void Aim(Vector3 position, Vector3 target) => _camera.LookAtFromPosition(position, target, Vector3.Up);

    private void SetBearing(float yaw) => _lamp.GlobalRotation = new Vector3(0, yaw, 0);

    private async Task CaptureCoast()
    {
        Aim(_lamp.GlobalPosition + new Vector3(190,18,80), _lamp.GlobalPosition + Vector3.Forward*130);
        await Capture("coast-off", LighthouseBeacon.BeamQuality.Off);
        await Capture("coast-high", LighthouseBeacon.BeamQuality.High);
    }

    private async Task CheckCloudWallLighting()
    {
        var weather = _game.Station.Ocean;
        weather.StartCloudWall(-2600f, seed: 73);
        var pupil = _lamp.GetNode<Node3D>("%LensAperture").GlobalPosition;
        if (weather.CloudWallCoverAt(pupil) < 0.99f)
            throw new InvalidOperationException("The tower must be underneath the mature cloud wall.");
        Aim(pupil + new Vector3(97, 6, -26), pupil + new Vector3(0, -6, -35));
        using var lit = await CaptureFrame("cloud-wall-lighthouse", LighthouseBeacon.BeamQuality.High);
        _lamp.Powered = false;
        using var dark = await CaptureFrame("cloud-wall-lighthouse-off", LighthouseBeacon.BeamQuality.High);
        _lamp.Powered = true;
        foreach (float run in new[] { 6f, 18f, 42f, 80f })
        {
            var pixel = (Vector2I)_camera.UnprojectPosition(pupil + Vector3.Forward * run).Round();
            var offset = pixel - lit.GetSize() / 2;
            float contrast = MeanAt(lit, offset, 2).R - MeanAt(dark, offset, 2).R;
            GD.Print($"Detailed shaft at {run:F0} m from the lens: SDR red contrast {contrast:F3}.");
            if (contrast < 0.025f) throw new InvalidOperationException("The detailed shaft lost its near-lens contrast under the cloud wall.");
        }
        await CheckExteriorFill(pupil);
        weather.ClearCloudWall();
    }

    private async Task CheckExteriorFill(Vector3 pupil)
    {
        var fill = _lamp.GetNode<OmniLight3D>("%ChamberLight/ExteriorFill");
        var receiver = new MeshInstance3D { Mesh = new QuadMesh { Size = new(4f, 4f) } };
        _game.AddChild(receiver);
        receiver.LookAtFromPosition(pupil + new Vector3(24, 0, 5), fill.GlobalPosition, Vector3.Up, true);
        Aim(pupil + new Vector3(7, 6, 17), receiver.GlobalPosition);
        var lit = await Capture("cloud-wall-tower-fill", LighthouseBeacon.BeamQuality.High);
        fill.Hide();
        var dark = await Capture("cloud-wall-tower-fill-off", LighthouseBeacon.BeamQuality.High);
        fill.Show();
        receiver.QueueFree();
        GD.Print($"Cloud wall tower-side receiver: SDR luminance {dark.Luminance:F4} -> {lit.Luminance:F4}.");
        if (lit.Luminance < dark.Luminance + 0.025f)
            throw new InvalidOperationException("The lantern fill must reach surfaces away from the direct sweep.");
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
        await CheckBlocker("occluded");
        await CheckPupil();
        await CheckDistantPupil();
    }

    private async Task CheckLensAndStorm(Color lit, Color baseline)
    {
        SetBearing(Mathf.Pi / 2);
        var side = await Capture("single-past", LighthouseBeacon.BeamQuality.High);
        _lamp.OffshoreFaces = LighthouseBeacon.LensFaces.Four;
        var four = await Capture("four-faces", LighthouseBeacon.BeamQuality.High);
        SetBearing(0);
        _lamp.OffshoreFaces = LighthouseBeacon.LensFaces.Single;
        if (four.R - side.R < 0.035f) throw new InvalidOperationException("The orthogonal lens failed to sweep offshore.");
        _lamp.WeatherTransitionSeconds = 0.04f;
        _lamp.EnvironmentRate = 20;
        _lamp.SetWeather(WatchStation.SeaState.Squall);
        var rain = await Capture("storm-extinction", LighthouseBeacon.BeamQuality.High);
        GD.Print($"Far red, clear {lit.R:F3}, storm {rain.R:F3}, single turned {side.R:F3}, four {four.R:F3}.");
        float stormContrast = rain.R - baseline.R;
        if (stormContrast < MinimumStormShaftContrast || stormContrast > 0.35f * (lit.R - baseline.R))
            throw new InvalidOperationException("A 3.2 km shaft must remain visible through the squall while attenuating.");
        _lamp.SetWeather(WatchStation.SeaState.BlueHour);
        await Frames(8);
        _lamp.EnvironmentRate = 0;
    }

    private async Task CheckShaftPaint()
    {
        PlaceSideView();
        _game.Paint.SetPaintEnabled(false);
        float tint = await ShaftTintContrast("unpainted");
        using var profile = new OilPaintProfile();
        profile.ApplyPreset(IslandVisit.DefaultPaintPreset);
        if (profile.SetAmount("saturation", 0) != Error.Ok || profile.SetAmount("warmth", 0) != Error.Ok)
            throw new InvalidOperationException("Cannot set neutral pigments for the shaft comparison.");
        _game.Paint.Apply(profile, 0);
        _game.Paint.SetPaintEnabled(true);
        float remainingTint = await ShaftTintContrast("neutral-pigment");
        _game.ApplyPaint();

        GD.Print($"Offshore amber-violet color contrast before and after neutral pigments: {tint:F3}, {remainingTint:F3}.");
        if (tint < MinimumShaftTintContrast || remainingTint >= tint * MaximumNeutralTintFraction)
            throw new InvalidOperationException("The offshore shaft must take the oil paint pigment colors.");
    }

    private async Task<float> ShaftTintContrast(string label)
    {
        var amber = await Capture($"shaft-{label}-amber", LighthouseBeacon.BeamQuality.High);
        _lamp.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        var violet = await Capture($"shaft-{label}-violet", LighthouseBeacon.BeamQuality.High);
        _lamp.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Amber;
        return Mathf.Abs((amber.R - amber.B) - (violet.R - violet.B));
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

    private async Task CheckDistantPupil()
    {
        var lantern = _lamp.GlobalPosition;
        foreach (var (distance, yaw, quality) in SignalViews)
        {
            var eye = lantern + Vector3.Forward.Rotated(Vector3.Up, yaw) * distance;
            eye.Y = BoatEyeHeight;
            Aim(eye, lantern);
            await CheckDistantContrast(distance, yaw, quality);
        }
        await CheckBlocker("signal-blocked", radius: 1);
    }

    private async Task CheckDistantContrast(float distance, float yaw, LighthouseBeacon.BeamQuality quality)
    {
        string label = $"signal-{distance:0}";
        SetBearing(yaw);
        using var frame = await CaptureFrame(label + "-flash", quality);
        float flash = MeanAt(frame, default, radius: 1).R;
        float sky = MeanAt(frame, new Vector2I(0, -frame.GetHeight() / 4), radius: 4).R;
        SetBearing(yaw + Mathf.Pi / 2);
        var glow = await Capture(label + "-glow", quality, radius: 1);
        _lamp.Powered = false;
        var dark = await Capture(label + "-dark", quality, radius: 1);
        _lamp.Powered = true;
        SetBearing(0);
        GD.Print($"{distance:0} m lantern, SDR red dark {dark.R:F3}, glow {glow.R:F3}, flash {flash:F3}, sky {sky:F3}.");
        if (glow.R < dark.R + 0.07f || flash < glow.R + 0.12f)
            throw new InvalidOperationException("The distant lantern lost its steady glow or directional flash.");
        if (sky > 0.60f) throw new InvalidOperationException("Looking into the distant shaft washed out the night sky.");
    }

    private async Task CheckBlocker(string label, int radius = 4)
    {
        var blocker = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(6,6,1) } };
        _game.AddChild(blocker);
        blocker.GlobalTransform = _camera.GlobalTransform.TranslatedLocal(Vector3.Forward * 12);
        var lit = await Capture(label, LighthouseBeacon.BeamQuality.High, radius: radius);
        var dark = await Capture(label + "-off", LighthouseBeacon.BeamQuality.Off, radius: radius);
        blocker.QueueFree();
        if (Mathf.Abs(lit.R-dark.R) > 0.018f)
            throw new InvalidOperationException($"A foreground blocker leaked offshore light in {label}: {lit}, {dark}.");
    }

    private async Task<Color> Capture(string label, LighthouseBeacon.BeamQuality quality, Vector2I offset = default, int radius = 4)
    {
        using var image = await CaptureFrame(label, quality);
        return MeanAt(image, offset, radius);
    }

    private async Task<Image> CaptureFrame(string label, LighthouseBeacon.BeamQuality quality)
    {
        _lamp.OffshoreQuality = quality;
        await Frames(12);
        if (Root.GetCamera3D() != _camera) throw new InvalidOperationException("The offshore capture camera lost the viewport.");
        var image = SdrReferenceCapture.Read(Root);
        var result = image.SavePng(Output.PathJoin(label + ".png"));
        if (result == Error.Ok) return image;
        image.Dispose();
        throw new InvalidOperationException($"Cannot save the offshore capture {label}: {result}.");
    }

    private static Color MeanAt(Image image, Vector2I offset, int radius)
    {
        var center = image.GetSize()/2 + offset;
        Color sum = default;
        for (int y = -radius; y <= radius; ++y)
            for (int x = -radius; x <= radius; ++x) sum += image.GetPixelv(center + new Vector2I(x, y));
        int width = 2 * radius + 1;
        return sum / (width * width);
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
