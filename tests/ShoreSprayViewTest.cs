using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreSprayViewTest : AsyncSceneTest
{
    private const int MaxWaitFrames = 1500;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private Main _game;
    private Surf _surf;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Shore spray needs graphics readback.");
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(_game);
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = new Vector2I(800, 450);
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _game.Player.Lens;
        _eye.MakeCurrent();
        _surf = _game.Station.GetNode<Surf>("Weather/Sea/Surf");
        if (_game.Station.Clock.SetHour(15) != Error.Ok) throw new InvalidOperationException("Cannot set afternoon light.");
        _game.Station.Clock.SetProcess(false);
        await Frame();
        await Observe("sand", new Vector3(-9, 2.45f, 30.6f), new Vector3(-11.1f, 0.1f, 35.2f), 53, 1.7f);
        _game.Station.SetWeather(WatchStation.SeaState.Squall);
        await Observe("rock", new Vector3(-38.5f, 9.1f, -4.5f), new Vector3(-27.8f, 1.5f, -11.3f), 5, 6.2f);
        await ReleaseGame();
        Quit();
    }

    private async Task Observe(string name, Vector3 eye, Vector3 target, int site, float minimumSpeed)
    {
        var eyeOffset = Vector3.Up * SurveyWalker.EyeHeight;
        _game.Start.LookAtFromPosition(eye - eyeOffset, target - eyeOffset);
        _game.SpawnPlayer();
        int slot = site < Surf.BreakerSites ? site * Surf.SpraySheetsPerImpact
            : Surf.BreakerSites * Surf.SpraySheetsPerImpact + (site - Surf.BreakerSites) * Surf.BeachSheets;
        Color strike = await NextImpact(slot, minimumSpeed);
        int check = Mathf.Max(1, Mathf.RoundToInt(strike.B * 15 / 9.81f));
        int frames = _capture ? 72 : Math.Max(check + 1, name == "rock" ? 17 : 1);
        if (_capture) DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath($"res://.godot/shore-spray-{name}"));
        for (int frame = 0; frame < frames; frame++)
        {
            await Frame();
            await Frame();
            if (frame == check) await CheckSpray(name, strike);
            if (name == "rock" && frame == 16) await CheckWindSpray();
            if (_capture)
            {
                using var image = SdrReferenceCapture.Read(Root);
                if (image.SavePng($"res://.godot/shore-spray-{name}/{frame:D3}.png") != Error.Ok)
                    throw new InvalidOperationException("Could not save shore spray frame.");
            }
        }
    }

    private async Task CheckWindSpray()
    {
        var windSpray = _game.Station.GetNode<Spindrift>("Weather/Sea/Spindrift");
        Paused = true;
        double speed = windSpray.SpeedScale;
        windSpray.SpeedScale = 0;
        using var lit = await SettledFrame();
        windSpray.Hide();
        using var bare = await SettledFrame();
        windSpray.Show();
        using var restored = await SettledFrame();
        windSpray.SpeedScale = speed;
        Paused = false;
        int bright = 0, dark = 0;
        for (int y = lit.GetHeight() / 2; y < lit.GetHeight(); y++)
        for (int x = 0; x < lit.GetWidth(); x++)
        {
            float first = lit.GetPixel(x, y).Luminance, second = restored.GetPixel(x, y).Luminance;
            float water = bare.GetPixel(x, y).Luminance;
            if (Mathf.Min(first, second) - water > 0.025f) bright++;
            if (water - Mathf.Max(first, second) > 0.025f) dark++;
        }
        GD.Print($"Windborne spray over storm water: {bright} bright pixels, {dark} dark pixels.");
        if (bright < 12 || dark > Math.Max(10, bright / 30))
            throw new InvalidOperationException("Airborne water must remain visible without leaving black flecks on the sea.");
    }

    private async Task<Color> NextImpact(int slot, float minimumSpeed)
    {
        float previous = _surf.Multimesh.GetInstanceCustomData(slot).R;
        for (int frame = 0; frame < MaxWaitFrames; frame++)
        {
            await Frame();
            var strike = _surf.Multimesh.GetInstanceCustomData(slot);
            if (strike.R > previous && strike.B >= minimumSpeed) return strike;
            previous = strike.R;
        }
        throw new InvalidOperationException($"No qualifying shore impact at spray slot {slot}.");
    }

    private async Task CheckSpray(string name, Color strike)
    {
        Paused = true;
        using var on = await SettledFrame();
        _surf.Hide();
        using var off = await SettledFrame();
        _surf.Show();
        using var restored = await SettledFrame();
        if (OS.GetCmdlineUserArgs().Contains("--timing"))
            await ShoreSprayDrawTiming.Measure(name, _eye, _surf, _game.Station);
        Paused = false;
        if (_capture && (on.SavePng($"res://.godot/shore-spray-{name}-on.png") != Error.Ok
                || off.SavePng($"res://.godot/shore-spray-{name}-off.png") != Error.Ok))
            throw new InvalidOperationException("Cannot save matched spray captures.");
        int changed = 0;
        for (int y = on.GetHeight() / 5; y < on.GetHeight() * 4 / 5; y++)
        for (int x = on.GetWidth() / 5; x < on.GetWidth() * 4 / 5; x++)
        {
            float lit = off.GetPixel(x, y).Luminance;
            float foam = Mathf.Min(on.GetPixel(x, y).Luminance, restored.GetPixel(x, y).Luminance);
            if (foam - lit > 0.035f) changed++;
        }
        GD.Print($"{name} spray: launch={strike.B:F2} m/s, {changed} brighter pixels in the frozen patrol view.");
        if (changed < 35) throw new InvalidOperationException($"The {name} impact did not appear over the shore.");
    }

    private async Task<Image> SettledFrame()
    {
        for (int i = 0; i < 5; i++) await Frame();
        return SdrReferenceCapture.Read(Root);
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task ReleaseGame()
    {
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        ulong until = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < until) await ToSignal(this, SignalName.ProcessFrame);
    }
}
