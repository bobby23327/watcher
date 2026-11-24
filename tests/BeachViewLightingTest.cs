using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class BeachViewLightingTest : AsyncSceneTest
{
    private Main _game;
    private Camera3D _eye;
    private ShaderMaterial _sand;
    private Vector3 _standing;
    private readonly ShelfProfile _profile = GD.Load<ShelfProfile>("res://world/island/littoral/profile.tres");

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Beach lighting requires GPU readback.");
        SetUpPatrol();
        await FreezeAt(15);
        float sunny = await ShallowContrast("sun");
        float jump = await TurnOverDrySand();
        // Hold the same wave and exposed sand while the sky responds to the new solar direction.
        _game.Station.GetNode<Ocean>("Weather/Sea").ProcessMode = Node.ProcessModeEnum.Disabled;
        await FreezeAt(12);
        float cloudy = await ShallowContrast("cloud");
        GD.Print($"Beach patrol: dry sand turn={jump:F5}, shallow light P90 cloud={cloudy:F5}, sun={sunny:F5}.");
        await ReleasePatrol();
        if (jump > 0.006f) throw new InvalidOperationException("The same exposed sand changed brightness when the camera turned.");
        if (cloudy < 0.012f || sunny < 0.022f || sunny <= cloudy)
            throw new InvalidOperationException("Shallow ripples must be visible from shore under cloud and clearer in direct sun.");
        Quit();
    }

    private void SetUpPatrol()
    {
        Root.Size = new Vector2I(864, 486);
        _profile.Prepare();
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(_game);
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _game.Player.Lens;
        _eye.MakeCurrent();
        _standing = OnBed(-10, 32.5f) + Vector3.Up * 1.65f;
        _eye.LookAtFromPosition(_standing, OnBed(-10, 36.5f));
        _sand = (ShaderMaterial)_game.Station.GetNode<MeshInstance3D>("BasaltIsland/Littoral/ContinentalShelf").MaterialOverride;
    }

    private async Task FreezeAt(int hour)
    {
        Paused = false;
        if (_game.Station.Clock.SetHour(hour) != Error.Ok) throw new InvalidOperationException("Invalid patrol test hour.");
        _game.Station.Clock.SetProcess(false);
        await Draws(70);
        Paused = true;
    }

    private async Task<float> ShallowContrast(string sky)
    {
        _eye.LookAtFromPosition(_standing, OnBed(-10, 36.5f));
        float strength = _sand.GetShaderParameter("caustic_strength").AsSingle();
        if (strength <= 0) throw new InvalidOperationException("The patrol shelf is missing its live wave field.");
        using var on = await Capture();
        _sand.SetShaderParameter("caustic_strength", 0f);
        using var off = await Capture();
        _sand.SetShaderParameter("caustic_strength", strength);
        var differences = new List<float>();
        for (int z = 0; z < 24; z++)
        for (int x = 0; x < 40; x++)
        {
            Vector3 point = OnBed(-12 + x * 0.1f, 34.4f + z * 0.12f);
            float depth = _game.Station.SeaHeightAt(new Vector2(point.X, point.Z)) - point.Y;
            if (depth < 0.15f || depth > 1.8f) continue;
            var pixel = Pixel(point, on);
            differences.Add(Mathf.Abs(on.GetPixelv(pixel).Luminance - off.GetPixelv(pixel).Luminance));
        }
        if (differences.Count < 40) throw new InvalidOperationException("Too few submerged beach samples.");
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
        {
            if (on.SavePng($"res://.godot/beach-patrol-{sky}-on.png") != Error.Ok
                || off.SavePng($"res://.godot/beach-patrol-{sky}-off.png") != Error.Ok) throw new InvalidOperationException("Cannot save beach views.");
        }
        differences.Sort();
        return differences[(differences.Count - 1) * 9 / 10];
    }

    private async Task<float> TurnOverDrySand()
    {
        var patches = new List<Vector3>();
        for (int x = 0; x < 18; x++)
        for (int z = 0; z < 6; z++)
        {
            var p = OnBed(-10.9f + x * 0.10f, 32.55f + z * 0.095f);
            if (p.Y > _game.Station.SeaHeightAt(new Vector2(p.X, p.Z)) + 0.05f) patches.Add(p);
        }
        if (patches.Count < 12) throw new InvalidOperationException("Too few exposed sand samples.");
        AimAtFeet(0);
        using var first = await Capture();
        var before = patches.Select(p => PatchLuminance(first, Pixel(p, first))).ToArray();
        AimAtFeet(5);
        using var second = await Capture();
        var shifts = patches.Select((p, i) => Mathf.Abs(before[i] - PatchLuminance(second, Pixel(p, second)))).Order().ToArray();
        return shifts[shifts.Length / 2];
    }

    private void AimAtFeet(float degrees)
    {
        float yaw = Mathf.DegToRad(degrees);
        _eye.LookAtFromPosition(_standing, _standing + new Vector3(Mathf.Sin(yaw), -2.8f, Mathf.Cos(yaw)));
    }

    private Vector3 OnBed(float x, float z) => new(x, _profile.HeightAt(new Vector2(x, z)), z);

    private Vector2I Pixel(Vector3 p, Image image)
    {
        var uv = _eye.UnprojectPosition(p) / Root.GetVisibleRect().Size;
        var pixel = (Vector2I)(uv * image.GetSize());
        if (!new Rect2I(Vector2I.One * 2, image.GetSize() - Vector2I.One * 4).HasPoint(pixel) || _eye.IsPositionBehind(p))
            throw new InvalidOperationException($"Beach sample {p} is outside the camera.");
        return pixel;
    }

    private static float PatchLuminance(Image image, Vector2I center)
    {
        float sum = 0;
        for (int y = -2; y <= 2; y++)
        for (int x = -2; x <= 2; x++) sum += image.GetPixelv(center + new Vector2I(x, y)).Luminance;
        return sum / 25;
    }

    private async Task<Image> Capture()
    {
        await Draws(6);
        return SdrReferenceCapture.Read(Root);
    }

    private async Task Draws(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task ReleasePatrol()
    {
        Paused = false;
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        ulong until = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < until) await ToSignal(this, SignalName.ProcessFrame);
    }
}
