using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class BreathVaporRender : AsyncSceneTest
{
    // The fixture advances many simulated steps between engine physics frames.
    private readonly Node3D _world = new() { PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private readonly Camera3D _eye = new() { Near = 0.06f, Fov = 74 };
    private readonly DirectionalLight3D _sun = new() { LightEnergy = 1.7f };
    private PatrolBreathVapor _breath;
    private static readonly Vector3 EyePosition = new(0, 1.7f, 0);
    private const float SampleTime = 2.71f;
    private bool _capture;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Breath vapor regression requires Forward+ graphics.");
        _capture = OS.GetCmdlineUserArgs().Contains("--capture");
        SetUp();
        using var background = await Frame();
        Simulate(SampleTime, Vector3.Zero);
        using var lit = await Frame("front");
        var front = Cloud(lit, background);
        Expect(front.Change > 0.0008f && front.Center.Y > 0.5f, $"No near-mouth condensation: {front}.");
        await VerifyVolume(background, lit);
        await VerifyOcclusion();
        await VerifyWindAndDecay(background);
        await VerifyWalking(background);
        await VerifyCuts(background);
        if (OS.GetCmdlineUserArgs().Contains("--sequence")) await CapturePatrol();
        GD.Print("Breath vapor passed: world-space parallax, light, depth, wind, dilution, dry shelter and camera cuts.");
        Quit();
    }

    private void SetUp()
    {
        Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(640, 360);
        Root.AddChild(_world);
        _world.AddChild(new WorldEnvironment { Environment = new Godot.Environment {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.12f, 0.19f, 0.23f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.18f, ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled } });
        _world.AddChild(_eye);
        _eye.Position = EyePosition;
        _eye.MakeCurrent();
        _world.AddChild(_sun);
        _sun.RotationDegrees = new Vector3(-33, 145, 0);
        _breath = GD.Load<PackedScene>("res://game/breath_vapor/breath_vapor.tscn").Instantiate<PatrolBreathVapor>();
        _world.AddChild(_breath);
    }

    private async Task VerifyVolume(Image background, Image lit)
    {
        var parcel = _breath.GetNode<MeshInstance3D>("Exhale1");
        var anchor = parcel.GlobalPosition;
        _eye.RotateY(Mathf.Pi);
        _breath.Advance(0f, _eye, 1f, Vector3.Zero);
        using var turned = await Frame();
        Expect(parcel.GlobalPosition.IsEqualApprox(anchor) && Cloud(turned, background).Change < 0.00001f,
            "Turning around must leave the exhalation behind.");
        _eye.LookAtFromPosition(anchor + new Vector3(0.66f, 0.03f, 0.06f), anchor);
        _breath.Advance(0f, _eye, 1f, Vector3.Zero);
        using var side = await Frame("side");
        Expect(Cloud(side, background).Change > 0.0003f, "Released vapor vanished when viewed across the jet.");
        _eye.GlobalTransform = new Transform3D(Basis.Identity, anchor);
        _breath.Advance(0f, _eye, 1f, Vector3.Zero);
        using var inside = await Frame("inside");
        float near = Cloud(inside, background).Change;
        Expect(near is > 0.0005f and < 0.55f, $"Near-plane clipping erased or flooded the view inside a parcel: {near}.");
        _eye.GlobalTransform = new Transform3D(Basis.Identity, EyePosition);
        _sun.Visible = false;
        using var unlit = await Frame("shade");
        Expect(Cloud(unlit, lit).Change > Cloud(lit, background).Change * 0.18f, "Droplets ignored the directional light.");
        _sun.Visible = true;
    }

    private async Task VerifyOcclusion()
    {
        var wall = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1, 1, 0.008f) },
            Position = EyePosition + Vector3.Forward * 0.083f };
        _world.AddChild(wall);
        using var behind = await Frame("occluded");
        _breath.Hide();
        using var blank = await Frame();
        Expect(Cloud(behind, blank).Change < 0.00002f, "Condensation was composited in front of an opaque near wall.");
        _breath.Show();
        wall.QueueFree();
        await ToSignal(wall, Node.SignalName.TreeExited);
    }

    private async Task VerifyWindAndDecay(Image background)
    {
        _breath.Reset();
        Simulate(SampleTime, Vector3.Left * 12);
        using var west = await Frame("left");
        _breath.Reset();
        Simulate(SampleTime, Vector3.Right * 12);
        using var east = await Frame("right");
        var left = Cloud(west, background);
        var right = Cloud(east, background);
        GD.Print($"Opposed winds, mean RGB changes {left.Change:F5}/{right.Change:F5}, centres {left.Center}/{right.Center}.");
        Expect(left.Change > 0.00025f && right.Change > 0.00025f && right.Center.X - left.Center.X > 0.08f,
            "Wind reversal failed to carry visible vapor across the sight line.");
        Simulate(1.6f, Vector3.Right * 12);
        using var clear = await Frame();
        Expect(Cloud(clear, background).Change < 0.00002f, "A parcel remained visible between breaths.");
    }

    private async Task VerifyCuts(Image background)
    {
        _breath.Reset();
        Simulate(SampleTime, Vector3.Zero);
        _breath.Advance(0, _eye, 0, Vector3.Zero);
        using var dry = await Frame();
        Expect(Cloud(dry, background).Change < 0.00001f, "Dry shelter must clear the last exhalation.");
        Simulate(SampleTime, Vector3.Zero);
        var next = new Camera3D { Transform = _eye.Transform };
        _world.AddChild(next);
        next.MakeCurrent();
        _breath.Advance(0, next, 1f, Vector3.Zero);
        using var cut = await Frame();
        Expect(Cloud(cut, background).Change < 0.00001f, "The survey camera inherited another observer's breath.");
    }

    private async Task VerifyWalking(Image background)
    {
        _breath.Reset();
        const float stride = 2.35f / 120f;
        for (int frame = 0; frame < (int)(SampleTime * 120); frame++)
        {
            _eye.Position += Vector3.Forward * stride;
            _breath.Advance(1f / 120f, _eye, 1, Vector3.Zero);
        }
        using var passing = await Frame("walking");
        var walking = Cloud(passing, background);
        GD.Print($"Walking condensation mean RGB change {walking.Change:F6} at {walking.Center}.");
        Expect(walking.Change > 0.0008f, "The walker outran the jet before it left the mouth.");
        _eye.Position = EyePosition;
    }

    private async Task CapturePatrol()
    {
        const string folder = "res://.godot/breath-patrol";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder)) != Error.Ok)
            throw new InvalidOperationException("Cannot create breath patrol capture folder.");
        _world.GetChild<WorldEnvironment>(0).Free();
        _sun.Hide();
        _eye.MakeCurrent();
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _world.AddChild(station);
        station.Clock.SetHour(16.8);
        station.Ocean.TransitionSeconds = 0.05f;
        station.SetWeather(WatchStation.SeaState.Squall);
        _eye.LookAtFromPosition(new(-39, 17.1f, 31), new Vector3(0, 25f, 0));
        for (int i = 0; i < 16; i++) await ToSignal(this, SignalName.ProcessFrame);
        var wind = station.Ocean.Conditions.Velocity;
        var transport = new Vector3(wind.X, 0, wind.Y);
        _breath.Reset();
        Simulate(2.12f, transport);
        for (int i = 0; i < 36; i++)
        {
            Simulate(1f / 24, transport);
            using var image = await Frame();
            if (image.SavePng($"{folder}/{i:D3}.png") != Error.Ok)
                throw new InvalidOperationException("Unable to save patrol frame.");
            if (i == 12) await InspectPatrolLight(station);
        }
    }

    private async Task InspectPatrolLight(WatchStation station)
    {
        station.ProcessMode = Node.ProcessModeEnum.Disabled;
        Engine.TimeScale = 0;
        using var mist = await Frame("patrol-lit");
        _breath.Hide();
        using var coast = await Frame("patrol-clear");
        var change = Cloud(mist, coast);
        GD.Print($"Patrol twilight vapor, RGB change {change.Change:F6}, centre {change.Center}, active eye {_eye.Current}.");
        Expect(change.Change > 0.00025f, $"Twilight condensation disappeared against the island: {change}.");
        _breath.Show();
        Engine.TimeScale = 1;
        station.ProcessMode = Node.ProcessModeEnum.Inherit;
    }

    private void Simulate(float duration, Vector3 wind)
    {
        const float step = 1f / 120;
        for (float t = 0; t < duration; t += step)
            _breath.Advance(Mathf.Min(step, duration - t), _eye, 1f, wind);
    }

    private async Task<Image> Frame(string name = null)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = SdrReferenceCapture.Read(Root);
        if (_capture && name != null && image.SavePng($"res://.godot/breath-{name}.png") != Error.Ok)
            throw new InvalidOperationException("Unable to save the breath regression capture.");
        return image;
    }

    private static (float Change, Vector2 Center) Cloud(Image image, Image reference)
    {
        int width = image.GetWidth(), height = image.GetHeight();
        float sum = 0;
        var weighted = Vector2.Zero;
        for (int y = 0; y < height; y += 2) for (int x = 0; x < width; x += 2)
        {
            var a = image.GetPixel(x, y);
            var b = reference.GetPixel(x, y);
            float difference = (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B)) / 3;
            sum += difference;
            weighted += new Vector2(x / (float)width, y / (float)height) * difference;
        }
        return (sum * 4f / (width * height), weighted / Mathf.Max(sum, 0.00001f));
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
