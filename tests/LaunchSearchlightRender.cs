using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class LaunchSearchlightRender : AsyncSceneTest
{
    private const float SearchlightHalfAngle = 26f;
    private const float ForegroundWaterProbeMeters = 20f;
    private const float MaximumWaterCyanExcess = 0.06f;
    private const int SampleHalfWidth = 8;
    private const int SampleHalfHeight = 3;

    private Main _game;
    private MeshInstance3D _pile;
    private SurveyBoat Boat => _game.Voyage.Boat;
    private Camera3D Eye => _game.Player.Lens;
    private static bool SaveCaptures => Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;
    private readonly string _save = $"user://searchlight-{Guid.NewGuid():N}.json";

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The helm test requires Forward+.");
        PrepareNight();
        try
        {
            await CheckFromHelm();
            await CheckCloudWallFill();
            if (SaveCaptures) await CaptureQuarterView();
            CheckManualSwitch();
        }
        finally
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            _game.QueueFree();
            await ToSignal(_game, Node.SignalName.TreeExited);
            File.Delete(ProjectSettings.GlobalizePath(_save));
        }
        Quit();
    }

    private void PrepareNight()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new(800, 450);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _save;
        Root.AddChild(_game);
        _game.Voyage.SetPhysicsProcess(false);
        if (_game.Station.SetWeatherPreset(WeatherPreset.DeadCalm) != Error.Ok ||
            _game.Station.Clock.SetHour(0) != Error.Ok || _game.Station.Clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Cannot stage a calm midnight sea.");
        var sea = _game.Station.Ocean.Sea;
        sea.SetPatrolWaves(false, 0);
        sea.ClearSpecialWaves();
        sea.SetSeaState(Vector2.Zero);
        Boat.Place(new(220, sea.TideLevel, 220), 0, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0);
        Boat.Freeze = true;
        _game.Player.TakeHelm(Boat.Seat, 0, 0);
        _game.Player.SetProcessUnhandledInput(false);
        Eye.MakeCurrent();
        _game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        _pile = new MeshInstance3D { Mesh = new BoxMesh { Size = new(2.0f, 5, 0.5f) } };
        Boat.AddChild(_pile);
        _pile.Position = new(3.5f, 0, -34);
    }

    private async Task CheckFromHelm()
    {
        var lamp = Boat.Panel.Searchlight;
        if (lamp.Visible) throw new InvalidOperationException("A new launch must start with its searchlight off.");
        if (!Mathf.IsEqualApprox(lamp.SpotAngle, SearchlightHalfAngle))
            throw new InvalidOperationException("The searchlight must cover a full 52-degree cone.");
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var lit = await Capture("on");
        if (!lamp.IsVisibleInTree()) throw new InvalidOperationException("The midnight helm did not switch on the lamp.");
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var dark = await Capture("off");
        CheckSurfaceLighting(lit, dark);
        CheckAirborneBeam(lit, dark);
        var instruments = Boat.GetNode<SpotLight3D>("Deck/NightLights/InstrumentLight");
        instruments.Hide();
        using var unlit = await Capture("instrument-off");
        instruments.Show();
        float spill = Difference(dark, unlit, new(-.43f,1.586f,-.50f));
        GD.Print($"Hooded instrument light on the console top: {spill:F4}.");
        if (Mathf.Abs(spill) > .015f) throw new InvalidOperationException("Instrument lighting leaked through the console.");
    }

    private void CheckSurfaceLighting(Image lit, Image dark)
    {
        Color water = AddedLight(lit, dark, new(0, 0, -23));
        Color foreground = AddedLight(lit, dark, Vector3.Forward * ForegroundWaterProbeMeters);
        float outside = Difference(lit, dark, new(15, 0, -23));
        float pile = Difference(lit, dark, new(3.5f, 0.95f, -33.75f));
        float cyanExcess = (foreground.G + foreground.B) * 0.5f - foreground.R;
        GD.Print($"Midnight helm: water {water.Luminance:F4}, cyan excess {cyanExcess:F4}, outside {outside:F4}, pile {pile:F4}.");
        if (water.Luminance < 0.035f || water.Luminance < outside + 0.025f || pile < 0.05f)
            throw new InvalidOperationException("The beam must distinguish water inside its cone and reveal the mooring pile.");
        if (cyanExcess > MaximumWaterCyanExcess)
            throw new InvalidOperationException("Blue-green scattering is overpowering the sea in the beam.");
    }

    private void CheckAirborneBeam(Image lit, Image dark)
    {
        var aboveWater = new Vector3(0, 3.35f, -23);
        float core = Difference(lit, dark, aboveWater);
        float fringe = Difference(lit, dark, aboveWater + 5.8f * Vector3.Right);
        float outside = Difference(lit, dark, aboveWater + 13f * Vector3.Right);
        GD.Print($"Midnight airborne beam: core {core:F4}, fringe {fringe:F4}, outside {outside:F4}.");
        if (core < 0.05f || core < fringe + 0.02f || fringe < outside + 0.01f || Mathf.Abs(outside) > 0.01f)
            throw new InvalidOperationException("The open-water beam must have a bright core and a soft fringe against clear air.");
    }

    private async Task CheckCloudWallFill()
    {
        _pile.QueueFree();
        var weather = _game.Station.Ocean;
        weather.StartCloudWall(-2600f, seed: 73);
        if (weather.CloudWallCoverAt(Boat.GlobalPosition) < 0.99f)
            throw new InvalidOperationException("The launch must be underneath the mature cloud wall.");
        var camera = MakeQuarterCamera(new(10, 5, 5), new(0, 1.2f, -7));
        var berth = new MeshInstance3D { Mesh = new BoxMesh { Size = new(1.7f, 1.7f, 0.7f) } };
        Boat.AddChild(berth);
        berth.Position = new(4.8f, 0.85f, -8f);
        await CheckBowReceiver();
        berth.QueueFree();
        if (SaveCaptures) await CapturePowered("wall-quarter");
        Eye.MakeCurrent();
        camera.QueueFree();
        weather.ClearCloudWall();
    }

    private async Task CheckBowReceiver()
    {
        var fill = Boat.GetNode<OmniLight3D>("Deck/BowFill");
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var lit = await Capture("wall-on");
        fill.Hide();
        using var direct = await Capture("wall-direct");
        fill.Show();
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var dark = await Capture("wall-off");
        var face = new Vector3(4.8f, 1.02f, -7.65f);
        float spill = Difference(lit, direct, face);
        float total = Difference(lit, dark, face);
        GD.Print($"Cloud wall bow-side receiver: fill {spill:F4}, total {total:F4}.");
        if (fill.IsVisibleInTree() || spill < 0.025f || total < 0.025f)
            throw new InvalidOperationException("The powered searchlight must lift the bow-side receiver outside the main cone.");
    }

    private async Task CaptureQuarterView()
    {
        var camera = MakeQuarterCamera(new(13, 6, 10), new(0, 1.8f, -12));
        await CapturePowered("quarter");
        Eye.MakeCurrent();
        camera.QueueFree();
    }

    private Camera3D MakeQuarterCamera(Vector3 eye, Vector3 target)
    {
        var camera = (Camera3D)Eye.Duplicate();
        camera.Fov = 56;
        Boat.AddChild(camera);
        camera.LookAtFromPosition(Boat.ToGlobal(eye), Boat.ToGlobal(target));
        camera.MakeCurrent();
        return camera;
    }

    private async Task CapturePowered(string label)
    {
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var image = await Capture(label);
        Boat.Panel.Activate(HelmButton.Searchlight);
    }

    private void CheckManualSwitch()
    {
        var lamp = Boat.Panel.Searchlight;
        _game.Station.Clock.SetHour(12);
        _game.Voyage._Process(0);
        Boat.Panel.Activate(HelmButton.Searchlight);
        if (!lamp.IsVisibleInTree()) throw new InvalidOperationException("The switch must also work by day.");
        _game.Station.Clock.SetHour(0);
        _game.Voyage._Process(0);
        if (!lamp.IsVisibleInTree()) throw new InvalidOperationException("Nightfall changed the switch setting.");
        _game.Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, 0, 0, Vector3.Zero);
        _game.Voyage._Process(0);
        if (!lamp.IsVisibleInTree()) throw new InvalidOperationException("Leaving the helm changed the switch setting.");
    }

    private float Difference(Image lit, Image dark, Vector3 target) => AddedLight(lit, dark, target).Luminance;

    private Color AddedLight(Image lit, Image dark, Vector3 target)
    {
        var center = (Vector2I)Root.GetCamera3D().UnprojectPosition(Boat.ToGlobal(target)).Round();
        if (!new Rect2I(0, 0, lit.GetWidth(), lit.GetHeight()).Grow(-SampleHalfWidth).HasPoint(center))
            throw new InvalidOperationException($"Searchlight sample outside the helm view at {center}.");
        Color sum = default;
        for (int y = -SampleHalfHeight; y <= SampleHalfHeight; y++)
        for (int x = -SampleHalfWidth; x <= SampleHalfWidth; x++)
        {
            Vector2I p = center + new Vector2I(x, y);
            sum += lit.GetPixelv(p) - dark.GetPixelv(p);
        }
        return sum / ((SampleHalfHeight * 2 + 1) * (SampleHalfWidth * 2 + 1));
    }

    private async Task<Image> Capture(string state)
    {
        for (int i = 0; i < 24; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage();
        if (SaveCaptures &&
            image.SavePng($"res://.godot/helm-searchlight-{state}.png") != Error.Ok)
            throw new IOException("Cannot write the helm reference frame.");
        await ToSignal(this, SignalName.ProcessFrame);
        return image;
    }
}
