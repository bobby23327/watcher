using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class RainCurtainSweep : AsyncSceneTest
{
    private const string Output = "res://.godot/rain-curtain-sweep";
    private const int WarmupFrames = 72;
    private const int Samples = 120;
    private static readonly Vector2I NativeSize = new(1920, 1080);
    private static readonly (string Name, float Angle)[] Phases = [("enter", -4f), ("center", 0f), ("exit", 4f)];
    private Main _game;
    private LighthouseBeacon _beacon;
    private LayeredRain _rain;
    private FogVolume _curtain;
    private Camera3D _eye;
    private string _directory;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The rain curtain sweep needs Forward+ rendering.");
        var args = OS.GetCmdlineUserArgs();
        var label = args.Single(arg => arg.StartsWith("--label=", StringComparison.Ordinal))[8..];
        if (label.Length == 0 || label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("Use a nonempty alphanumeric capture label.");
        _directory = $"{Output}/{label}";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(_directory));
        var size = args.Contains("--1440p") ? new Vector2I(2560, 1440) : NativeSize;
        if (args.Contains("--paired") && args.Contains("--baseline"))
            throw new ArgumentException("A paired capture loads both the project and baseline shaders.");
        OpenPatrol(size, args.Contains("--baseline"));
        await DrawFrames(WarmupFrames);
        if (Root.GetTexture().GetSize() != size || Root.Scaling3DScale != 1f || Root.Msaa3D != Viewport.Msaa.Msaa2X)
            throw new InvalidOperationException("The capture must use the requested native size and 2x MSAA.");
        if (args.Contains("--paired")) await MeasurePair(label);
        else if (args.Contains("--measure")) await MeasureSweep(_directory);
        else await CaptureSweep();
        _game.QueueFree();
        await DrawFrames(8);
        Quit();
    }

    private void OpenPatrol(Vector2I size, bool baseline)
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = size;
        Root.Unresizable = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GD.Seed(47149);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.VoyageSavePath = ProjectSettings.GlobalizePath($"{_directory}/voyage.json");
        _game.PaintProfilePath = $"{_directory}/paint.cfg";
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = $"{_directory}/settings.cfg";
        Root.AddChild(_game);
        ConfigurePatrol(baseline);
    }

    private void ConfigurePatrol(bool baseline)
    {
        var station = _game.Station;
        _beacon = station.RequireFixture<LighthouseBeacon>(station.Coast.BeaconFixture);
        _beacon.RotationsPerMinute = 0;
        station.Clock.SetHour(0);
        station.Clock.SetRateMultiplier(0);
        _game.Voyage.SetPlayerActive(false);
        _eye = (Camera3D)_game.Player.Lens.Duplicate();
        _game.AddChild(_eye);
        var lens = _beacon.GetNode<Node3D>("%LensAperture").GlobalPosition;
        _eye.LookAtFromPosition(lens + new Vector3(56, -6, -78), lens + new Vector3(0, -9, -42));
        _eye.MakeCurrent();
        station.Ocean.SetRainUpgrade(RainUpgradeFeatures.Off);
        _rain = station.Ocean.Rain;
        SetParticleSeeds();
        _curtain = _rain.GetNode<FogVolume>("DistantCurtain");
        if (baseline) SwitchCurtainShader(LoadBaseline());
        SetRain(100f);
        SetAngle(0f);
    }

    private void SetParticleSeeds()
    {
        var near = _rain.GetNode<GpuParticles3D>("NearDrops");
        _rain.UseFixedSeed = near.UseFixedSeed = true;
        _rain.Seed = 721;
        near.Seed = 227;
        _rain.Restart(true);
        near.Restart(true);
    }

    private static Shader LoadBaseline()
    {
        string source = File.ReadAllText(ProjectSettings.GlobalizePath($"{Output}/baseline.gdshader.txt"));
        foreach (string include in new[] { "squall_sheets", "rain_shelter", "precipitation_cover" })
            source = source.Replace($"\"{include}.gdshaderinc\"", $"\"res://world/weather/{include}.gdshaderinc\"", StringComparison.Ordinal);
        return new Shader { Code = source };
    }

    private void SwitchCurtainShader(Shader shader)
    {
        const string prefix = "shader_parameter/";
        var material = (ShaderMaterial)_curtain.Material;
        if (material.Shader == shader) return;
        var properties = material.GetPropertyList();
        var parameters = properties.Select(property => property["name"].AsString())
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => (Name: name[prefix.Length..], Value: material.Get(name))).ToArray();
        material.Shader = shader;
        foreach (var (name, value) in parameters) material.SetShaderParameter(name, value);
    }

    private void SetRain(float rate)
    {
        _game.Station.SetWeather(WatchStation.SeaState.Squall);
        _game.Station.Ocean.SetConditions(new AirConditions(270f, 24f, rate));
        _rain.Follow(_eye.GlobalPosition, 0f);
        if (!_curtain.IsVisibleInTree()) throw new InvalidOperationException("The capture lost its volume of rain.");
    }

    private void SetAngle(float degrees) => _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(degrees), 0f);

    private async Task CaptureSweep()
    {
        foreach (var (name, angle) in Phases)
        {
            SetAngle(angle);
            await SaveFrame($"strong-{name}");
        }
        SetRain(40f);
        SetAngle(0f);
        await SaveFrame("steady-center");
        _curtain.Hide();
        await SaveFrame("curtain-hidden");
    }

    private async Task SaveFrame(string name)
    {
        await DrawFrames(8);
        using var image = SdrReferenceCapture.Read(Root);
        var status = image.SavePng($"{_directory}/{name}.png");
        if (status != Error.Ok) throw new IOException($"Unable to save {name}: {status}.");
    }

    private async Task MeasurePair(string label)
    {
        using var baseline = LoadBaseline();
        var candidate = ((ShaderMaterial)_curtain.Material).Shader;
        foreach (var name in new[] { "A1", "B1", "B2", "A2" })
        {
            var directory = $"{Output}/{label}-{name}";
            Directory.CreateDirectory(ProjectSettings.GlobalizePath(directory));
            SwitchCurtainShader(name[0] == 'A' ? baseline : candidate);
            await DrawFrames(WarmupFrames);
            await MeasureSweep(directory);
            GD.Print($"Rain curtain timing finished: {label}-{name}.");
        }
        SwitchCurtainShader(candidate);
    }

    private async Task MeasureSweep(string directory)
    {
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        using var csv = File.CreateText(ProjectSettings.GlobalizePath($"{directory}/frames.csv"));
        csv.WriteLine("phase,frame,root_gpu_ms,wall_ms");
        foreach (var (name, angle) in Phases)
        {
            SetAngle(angle);
            await DrawFrames(24);
            long previous = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < Samples; frame++)
            {
                await DrawFrames(1);
                long now = Stopwatch.GetTimestamp();
                double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
                if (!(gpu > 0)) throw new InvalidOperationException($"Invalid GPU timestamp for {name} frame {frame}.");
                csv.WriteLine(FormattableString.Invariant($"{name},{frame},{gpu:F4},{Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds:F4}"));
                previous = now;
            }
        }
    }

    private async Task DrawFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
