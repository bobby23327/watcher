using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class WeatherLifecycleReplay : AsyncSceneTest
{
    private const int Seed = 718;
    private const int SettledFrames = 8;
    private const int TimingFrames = 120;
    private const ulong MaximumOpeningWaitMilliseconds = 600_000;
    private const double AfternoonHour = 14;
    private const double FormationSampleAge = 30;
    private const double MixedStormSampleAge = 620;
    private const float PreviewLookoutOffsetMetres = 2100f;
    private Main _game;
    private Weather _weather;
    private Camera3D _eye;
    private ShaderMaterial _clouds;
    private string _output;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingDriverName() != "d3d12")
            throw new InvalidOperationException("The formal weather replay requires Forward+ on D3D12.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        _output = ProjectSettings.GlobalizePath(OS.GetCmdlineUserArgs().First());
        Directory.CreateDirectory(_output);
        await OpenPatrol();
        var arguments = OS.GetCmdlineUserArgs();
        if (arguments.Contains("--timings")) await MeasureWeather();
        else if (arguments.Contains("--preview-transition")) await CapturePreviewTransition();
        else await CaptureProcesses();
        GD.Print($"Formal weather replay completed in {_output}.");
        Quit();
    }

    private async Task OpenPatrol()
    {
        ulong opened = Time.GetTicksMsec();
        GD.Print("Loading formal patrol for weather replay.");
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = Path.Combine(_output, "patrol-fixture.json");
        _game.GetNode("SettingsPanel").Set("ConfigPath", Path.Combine(_output, "patrol-settings.cfg"));
        Root.AddChild(_game);
        while (!_game.OpeningComplete)
        {
            if (Time.GetTicksMsec() - opened > MaximumOpeningWaitMilliseconds)
                throw new TimeoutException("Formal patrol did not finish opening before the weather replay.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        _weather = _game.Station.Ocean;
        _clouds = _weather.GetNode<MaritimeLight>("MaritimeAir").Clouds;
        var lens = _game.Player.Lens;
        _eye = new Camera3D { Fov = lens.Fov, Near = lens.Near, Far = lens.Far, Compositor = lens.Compositor };
        _game.AddChild(_eye);
        _eye.GlobalTransform = lens.GlobalTransform;
        _eye.MakeCurrent();
        _weather.SetProcess(false);
        if (_weather.Clock.SetHour(AfternoonHour) != Error.Ok) throw new InvalidOperationException("Invalid replay time.");
        await DrawFrames(SettledFrames);
        GD.Print($"Weather replay extent={Root.GetTexture().GetSize()} scale={Root.Scaling3DScale:F2} msaa={Root.Msaa3D} ready_ms={Time.GetTicksMsec() - opened}.");
    }

    private async Task CaptureProcesses()
    {
        await CaptureProcess("storm_landfall", 90, 150);
        await CaptureProcess("storm_offshore", 90, 150);
        await CaptureProcess("coastal_shower", 45, 75);
        Start("global_mammatus");
        Aim(new(-1, 0.42f, 0.42f));
        await Capture("global_mammatus-approach", 34);
        await Capture("global_mammatus-crossing", 12);
        await Capture("global_mammatus-covered", 30);
        await Capture("global_mammatus-clearing", 147);
        await Capture("global_mammatus-clear", 26);
    }

    private async Task CaptureProcess(string name, int formation, int dissipation)
    {
        var process = Start(name);
        double lifetime = process.Stages.TakeWhile(stage => stage.Cell != WeatherCellKind.None).Sum(stage => stage.DurationSeconds);
        AimAtCell();
        await Capture($"{name}-forming", formation * 0.35);
        await Capture($"{name}-mature", formation * 0.65);
        Advance(lifetime - formation - dissipation);
        AimAtCell();
        await Capture($"{name}-departing", 0);
        await Capture($"{name}-fading", dissipation * 0.55);
        await Capture($"{name}-dispersed", dissipation * 0.45);
    }

    private async Task CapturePreviewTransition()
    {
        _weather.ReplayPreview(WeatherPreset.Supercell);
        Advance(90);
        AimAtCell();
        var view = -_eye.GlobalBasis.Z;
        _eye.GlobalPosition += new Vector3(view.X, 0f, view.Z).Normalized() * PreviewLookoutOffsetMetres;
        await Capture("preview-supercell", 0);
        _weather.ReplayPreview(WeatherPreset.Mammatus);
        await Capture("preview-switch", 0);
        await Capture("preview-overlap-38s", 37.5);
        await Capture("preview-overlap-75s", 37.5);
        await Capture("preview-mammatus", 75);
    }

    private WeatherProcess Start(string name)
    {
        var process = _weather.Processes.Single(process => process.ResourcePath.GetFile() == name + ".tres");
        _weather.PlayProcess(process, Seed);
        return process;
    }

    private void AimAtCell()
    {
        var cell = _clouds.GetShaderParameter("storm_cell").AsVector4();
        Vector3 target = new(cell.X * 1000f, 0f, cell.Y * 1000f);
        var along = (target - _weather.GlobalPosition) with { Y = 0f };
        Aim(along.Normalized() + Vector3.Up * 0.16f);
    }

    private void Aim(Vector3 direction)
    {
        var coast = _weather.GlobalPosition;
        _eye.GlobalPosition = coast + new Vector3(direction.X * 340f, 82f, direction.Z * 340f);
        _eye.LookAt(_eye.GlobalPosition + direction);
    }

    private void Advance(double seconds)
    {
        for (double advanced = 0; advanced < seconds; advanced++)
            _weather._Process(Math.Min(1d, seconds - advanced));
    }

    private async Task Capture(string label, double seconds)
    {
        Advance(seconds);
        await DrawFrames(SettledFrames);
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng(Path.Combine(_output, label + ".png")) != Error.Ok)
            throw new IOException($"Could not write {label}.");
        var cell = _clouds.GetShaderParameter("storm_cell").AsVector4();
        var front = _clouds.GetShaderParameter("mammatus_cover").AsSingle();
        GD.Print($"{label} stage={_weather.CurrentStage?.DisplayName ?? _weather.Preset.ToString()} cell={cell} mammatus={front:F3}");
    }

    private async Task MeasureWeather()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        Start("storm_landfall");
        Advance(FormationSampleAge);
        AimAtCell();
        ulong firstVisible = Time.GetTicksUsec();
        await DrawFrames(1);
        GD.Print($"Weather first visible draw wall_ms={(Time.GetTicksUsec() - firstVisible) / 1000d:F3}.");
        await MeasureFrames("formation", 1f);
        _weather.SetProcess(false);
        Advance(MixedStormSampleAge - FormationSampleAge);
        Aim(new(-0.86f, 0.2f, 0.49f));
        var position = _eye.GlobalPosition;
        var cells = new IDisposable[Weather.MaxEventStorms];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = _weather.SpawnStormCell(i % 2 == 0 ? WeatherCellKind.Supercell : WeatherCellKind.Thundershower,
                new Vector2(position.X - 4000 - i * 1900, position.Z + 1900 + i * 1600), 360, Seed + i + 1);
        Advance(95);
        await MeasureFrames("five-cells-20x", 20f);
        _weather.SetProcess(false);
        _weather.ReplayPreview(WeatherPreset.Mammatus);
        Advance(37.5);
        await MeasureFrames("preview-transition-20x", 20f);
        foreach (var cell in cells) cell.Dispose();
    }

    private async Task MeasureFrames(string label, float rate)
    {
        if (_weather.Clock.SetRateMultiplier(rate) != Error.Ok) throw new InvalidOperationException("Invalid replay rate.");
        _weather.SetProcess(true);
        await DrawFrames(SettledFrames);
        var lines = new string[TimingFrames + 1];
        lines[0] = "wall_ms,gpu_ms,allocated_bytes,video_bytes";
        ulong last = Time.GetTicksUsec();
        long allocated = GC.GetTotalAllocatedBytes(false);
        for (int i = 1; i < lines.Length; i++)
        {
            await DrawFrames(1);
            ulong now = Time.GetTicksUsec();
            long bytes = GC.GetTotalAllocatedBytes(false);
            var gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid());
            var video = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed);
            lines[i] = string.Create(CultureInfo.InvariantCulture, $"{(now - last) / 1000d:F3},{gpu:F3},{bytes - allocated},{video}");
            (last, allocated) = (now, bytes);
        }
        File.WriteAllLines(Path.Combine(_output, label + ".csv"), lines);
        _weather.Clock.SetRateMultiplier(1f);
    }

    private async Task DrawFrames(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
