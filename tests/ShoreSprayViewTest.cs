using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreSprayViewTest : AsyncSceneTest
{
    private const int MaxWaitFrames = 1200;
    private const int ProbeEveryFrames = 6;
    private const float MinimumEnergy = 0.55f;
    private const float StormWarmupSeconds = 8f;
    private const float IslandViewRadiusM = 45f;
    private const float FirstVisibleAge = 0.65f;
    private const float LastVisibleAge = 0.98f;
    private const float MinimumLuminanceChange = 0.025f;
    private const int MinimumVisiblePixels = 35;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private Main _game;
    private Ocean _ocean;
    private Surf _surf;
    private Camera3D _eye;
    private readonly record struct Contact(CoastalImpactCell Cell, Color Event);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Shore spray requires GPU readback.");
        SetUpPatrol();
        try
        {
            var hit = await FindRockSpray();
            FaceIncomingWave(hit);
            await Frame();
            Paused = true;
            await CheckSpray(hit);
            if (OS.GetCmdlineUserArgs().Contains("--timing"))
                await ShoreSprayDrawTiming.Measure(_eye, _surf, _game.Station);
            Paused = false;
            if (_capture) await CaptureSequence();
        }
        finally
        {
            Paused = false;
            await ReleaseGame();
        }
        Quit();
    }

    private void SetUpPatrol()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = new Vector2I(800, 450);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.GetNode<WatchStation>("WatchStation").InitialWeather = WatchStation.SeaState.Squall;
        Root.AddChild(_game);
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _game.Player.Lens;
        _eye.MakeCurrent();
        _ocean = _game.Station.GetNode<Ocean>("Weather/Sea");
        _surf = _ocean.GetNode<Surf>("Surf");
        if (_game.Station.Clock.SetHour(15) != Error.Ok) throw new InvalidOperationException("Cannot set afternoon light.");
        _game.Station.Clock.SetProcess(false);
    }

    private async Task<Contact> FindRockSpray()
    {
        var water = (ShaderMaterial)_ocean.MaterialOverride;
        for (int frame = 0; frame < MaxWaitFrames; frame++)
        {
            await Frame();
            if (frame % ProbeEveryFrames != 0) continue;
            using var events = _ocean.ImpactEvents.GetImage();
            float clock = (float)water.GetShaderParameter("wave_clock");
            if (clock < StormWarmupSeconds) continue;
            var hit = StrongestRock(events, clock);
            if (hit.HasValue) return hit.Value;
        }
        throw new InvalidOperationException($"No visible rising crest in {MaxWaitFrames} rendered frames across {_ocean.ImpactCells.Length} cells.");
    }

    private Contact? StrongestRock(Image events, float clock)
    {
        Contact? strongest = null;
        foreach (var cell in _ocean.ImpactCells)
        {
            if (cell.Kind != CoastalImpactKind.Rock || cell.Position.LengthSquared() > IslandViewRadiusM * IslandViewRadiusM) continue;
            var pixel = (Vector2I)(cell.Position + (Vector2)events.GetSize() * 0.5f).Floor();
            var hit = events.GetPixelv(pixel);
            float age = clock - hit.R;
            if (hit.B <= (strongest?.Event.B ?? MinimumEnergy) || age < FirstVisibleAge || age > LastVisibleAge) continue;
            strongest = new(cell, hit);
        }
        return strongest;
    }

    private void FaceIncomingWave(Contact hit)
    {
        var center = _ocean.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G + 1, hit.Cell.Position.Y));
        var outward = _ocean.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        var along = outward.Cross(Vector3.Up);
        var eye = center + outward * 10f + along * 4f + Vector3.Up * 2.8f;
        var height = Vector3.Up * SurveyWalker.EyeHeight;
        _game.Start.LookAtFromPosition(eye - height, center - height);
        _game.SpawnPlayer();
    }

    private async Task CheckSpray(Contact hit)
    {
        using var on = await SettledFrame();
        _surf.Hide();
        using var off = await SettledFrame();
        _surf.Show();
        using var restored = await SettledFrame();
        int changed = VisibleSprayPixels(on, off, restored);
        GD.Print($"Frozen patrol view at {hit.Cell.Position}: impact energy {hit.Event.B:F3}, {changed} repeatable spray pixels.");
        if (_capture && (on.SavePng("res://.godot/shore-spray-rock-on.png") != Error.Ok
            || off.SavePng("res://.godot/shore-spray-rock-off.png") != Error.Ok))
            throw new InvalidOperationException("Could not save the paired shoreline captures.");
        if (changed < MinimumVisiblePixels) throw new InvalidOperationException("The water column did not render over its impact site.");
    }

    private static int VisibleSprayPixels(Image first, Image bare, Image restored)
    {
        int changed = 0;
        for (int y = first.GetHeight() / 5; y < first.GetHeight() * 4 / 5; y++)
        for (int x = first.GetWidth() / 5; x < first.GetWidth() * 4 / 5; x++)
        {
            float initial = first.GetPixel(x, y).Luminance - bare.GetPixel(x, y).Luminance;
            float repeat = restored.GetPixel(x, y).Luminance - bare.GetPixel(x, y).Luminance;
            // A backlit plume can darken a bright horizon; both appearances must follow the visibility toggle.
            if (Math.Sign(initial) == Math.Sign(repeat) && Mathf.Min(Mathf.Abs(initial), Mathf.Abs(repeat)) > MinimumLuminanceChange)
                changed++;
        }
        return changed;
    }

    private async Task CaptureSequence()
    {
        const string path = "res://.godot/shore-spray-rock";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(path)) != Error.Ok)
            throw new InvalidOperationException("Could not create the spray capture directory.");
        for (int frame = 0; frame < 72; frame++)
        {
            await Frame();
            await Frame();
            using var image = SdrReferenceCapture.Read(Root);
            if (image.SavePng($"{path}/{frame:D3}.png") != Error.Ok) throw new InvalidOperationException("Could not save spray frame.");
        }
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
