using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class LaunchSearchlightRender : AsyncSceneTest
{
    private Main _game;
    private SurveyBoat Boat => _game.Voyage.Boat;
    private Camera3D Eye => _game.Player.Lens;
    private readonly string _save = $"user://searchlight-{Guid.NewGuid():N}.json";

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The helm test requires Forward+.");
        PrepareNight();
        try
        {
            await CheckFromHelm();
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
        var pile = new MeshInstance3D { Mesh = new BoxMesh { Size = new(2.0f, 5, 0.5f) } };
        Boat.AddChild(pile);
        pile.Position = new(3.5f, 0, -34);
    }

    private async Task CheckFromHelm()
    {
        var lamp = Boat.Panel.Searchlight;
        if (lamp.Visible) throw new InvalidOperationException("A new launch must start with its searchlight off.");
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var lit = await Capture("on");
        if (!lamp.IsVisibleInTree()) throw new InvalidOperationException("The midnight helm did not switch on the lamp.");
        Boat.Panel.Activate(HelmButton.Searchlight);
        using var dark = await Capture("off");
        float water = Difference(lit, dark, new(0, 0, -23));
        float outside = Difference(lit, dark, new(11, 0, -23));
        float pile = Difference(lit, dark, new(3.5f, 0.95f, -33.75f));
        GD.Print($"Midnight helm: water {water:F4}, outside beam {outside:F4}, mooring pile {pile:F4}.");
        if (water < 0.035f || water < outside + 0.025f || pile < 0.05f)
            throw new InvalidOperationException("The beam must distinguish water inside its cone and reveal the mooring pile.");
        var instruments = Boat.GetNode<SpotLight3D>("Deck/NightLights/InstrumentLight");
        instruments.Hide();
        using var unlit = await Capture("instrument-off");
        instruments.Show();
        float spill = Difference(dark, unlit, new(-.43f,1.586f,-.50f));
        GD.Print($"Hooded instrument light on the console top: {spill:F4}.");
        if (Mathf.Abs(spill) > .015f) throw new InvalidOperationException("Instrument lighting leaked through the console.");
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

    private float Difference(Image lit, Image dark, Vector3 target)
    {
        var center = (Vector2I)Eye.UnprojectPosition(Boat.ToGlobal(target)).Round();
        if (!new Rect2I(0, 0, lit.GetWidth(), lit.GetHeight()).Grow(-8).HasPoint(center))
            throw new InvalidOperationException($"Searchlight sample outside the helm view at {center}.");
        float sum = 0;
        for (int y = -3; y <= 3; y++)
        for (int x = -8; x <= 8; x++)
        {
            Vector2I p = center + new Vector2I(x, y);
            sum += lit.GetPixelv(p).Luminance - dark.GetPixelv(p).Luminance;
        }
        return sum / (7 * 17);
    }

    private async Task<Image> Capture(string state)
    {
        for (int i = 0; i < 24; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0 &&
            image.SavePng($"res://.godot/helm-searchlight-{state}.png") != Error.Ok)
            throw new IOException("Cannot write the helm reference frame.");
        await ToSignal(this, SignalName.ProcessFrame);
        return image;
    }
}
