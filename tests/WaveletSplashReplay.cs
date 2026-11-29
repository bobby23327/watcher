using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Environment = Godot.Environment;

public partial class WaveletSplashReplay : AsyncSceneTest
{
    private const int WarmupFrames = 390;
    private const int TimingFrames = 360;
    private const int ProbeFrames = 360;
    private const uint SprayLayer = 1 << 17;
    private const byte ProbeLevel = 5;
    private enum DrawMode { Composite, Suppress, Mask }
    private static readonly Vector3 Eye = new(12.0f, 1.62f, 820.0f);
    private static readonly Vector3 Look = new(-0.81f, -0.13f, 0.586f);
    private static readonly Vector2 Breeze = new Vector2(0.81f, -0.586f).Normalized() * 6f;
    private Ocean _sea;
    private GpuParticles3D _spray;
    private Camera3D _camera;
    private ShaderMaterial _water;
    private ShaderMaterial _probe;
    private static readonly StringName DrawModeUniform = "fixture_wavelet_mode";

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args is not (["timing", "on" or "off", _] or ["capture", _, _, _] or ["probe"]))
            throw new ArgumentException("Use -- probe, -- capture <first-frame> <frames> <directory>, or -- timing on|off <output.json>.");
        SetupSea();
        bool enabled = args is not ["timing", "off", _];
        ((ShaderMaterial)_spray.ProcessMaterial).SetShaderParameter("wavelet_splashes", enabled);
        if (args[0] != "timing") BindProbe();
        await Advance(WarmupFrames);
        switch (args[0])
        {
            case "timing": await Measure(enabled, ProjectSettings.GlobalizePath(args[2])); break;
            case "capture": await Capture(int.Parse(args[1]), int.Parse(args[2]), args[3]); break;
            case "probe": await Probe(); break;
        }
        Quit();
    }

    private void SetupSea()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        _camera = new Camera3D { Fov = 61f, Far = 4000f, Environment = CreateEnvironment() };
        Root.AddChild(new DirectionalLight3D { RotationDegrees = new(-30, 115, 0), LightEnergy = 0.72f });
        Root.AddChild(_camera);
        _camera.LookAtFromPosition(Eye, Eye + Look);
        _camera.MakeCurrent();
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        _spray = _sea.GetNode<GpuParticles3D>("Spindrift");
        _spray.UseFixedSeed = true;
        _spray.Seed = 241124;
        _spray.Layers = SprayLayer;
        Root.AddChild(_sea);
        _sea.EnableVoyage();
        _sea.SetTideLevel(0f);
        _sea.SetSeaState(Vector2.Zero);
        _sea.SetAirVelocity(Breeze);
        _water = (ShaderMaterial)_sea.MaterialOverride;
    }

    private static Environment CreateEnvironment() => new()
    {
        BackgroundMode = Environment.BGMode.Color,
        BackgroundColor = new(0.18f, 0.24f, 0.31f),
        AmbientLightSource = Environment.AmbientSource.Color,
        AmbientLightColor = new(0.65f, 0.73f, 0.84f),
    };

    private void BindProbe()
    {
        var original = (ShaderMaterial)((PrimitiveMesh)_spray.DrawPass1).Material;
        _probe = (ShaderMaterial)original.Duplicate();
        string code = original.Shader.Code;
        code = ReplaceMarker(code, "void fragment() {", """
            uniform int fixture_wavelet_mode;
            void fragment() {
                if (fixture_wavelet_mode == 1 && is_wavelet_splash(encoded_size)) discard;
                if (fixture_wavelet_mode == 2 && !is_wavelet_splash(encoded_size)) discard;
                vec3 fixture_ink = vec3(0.0);
            """);
        code = ReplaceMarker(code, "ROUGHNESS = film ?", """
            fixture_ink = film ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
                ROUGHNESS = film ?
            """);
        code = ReplaceMarker(code, "EMISSION = ALBEDO * spray_sky_fill;", """
            EMISSION = ALBEDO * spray_sky_fill;
                if (fixture_wavelet_mode == 2) {
                    ALBEDO = vec3(0.0);
                    SPECULAR = 0.0;
                    EMISSION = fixture_ink * 2.5;
                }
            """);
        _probe.Shader = new Shader { Code = code };
        foreach (var key in new StringName[] { "spray_billows", "wavelet_lace" })
            _probe.SetShaderParameter(key, original.GetShaderParameter(key));
        _spray.MaterialOverride = _probe;
    }

    private static string ReplaceMarker(string code, string marker, string replacement)
    {
        int index = code.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0 || index != code.LastIndexOf(marker, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected one production spray shader marker '{marker}'.");
        return code[..index] + replacement + code[(index + marker.Length)..];
    }

    private async Task Probe()
    {
        _camera.CullMask = SprayLayer;
        _camera.Environment.BackgroundColor = Colors.Black;
        SetDrawMode(DrawMode.Mask);
        var frames = new Vector2I[ProbeFrames];
        for (int frame = 0; frame < frames.Length; frame++)
        {
            await Advance(1);
            frames[frame] = ReadMask();
        }
        CheckContinuity(frames.Select(pixels => pixels.X).ToArray(), "beads");
        CheckContinuity(frames.Select(pixels => pixels.Y).ToArray(), "water tongue");
    }

    private static void CheckContinuity(int[] coverage, string layer)
    {
        int peak = Array.IndexOf(coverage, coverage.Max());
        int visible = coverage.Count(pixels => pixels >= 2);
        if (peak <= 0 || peak >= coverage.Length - 1 || coverage[peak] < 4 || visible < 5 || visible >= coverage.Length * 0.65 ||
            Math.Min(coverage[peak - 1], coverage[peak + 1]) < coverage[peak] * 0.35)
            throw new InvalidOperationException($"Expected sparse, continuous {layer}. Peak {coverage[peak]} pixels at {peak}, visible {visible} frames.");
        GD.Print($"Wavelet {layer}: peak {coverage[peak]} pixels at {peak}, adjacent {coverage[peak - 1]}/{coverage[peak + 1]}, visible {visible}/{coverage.Length} frames.");
    }

    private Vector2I ReadMask()
    {
        using var image = Root.GetTexture().GetImage();
        image.Convert(Image.Format.Rgb8);
        var bytes = image.GetData();
        var pixels = Vector2I.Zero;
        for (int i = 0; i < bytes.Length; i += 3)
        {
            if (bytes[i] > ProbeLevel) pixels.X++;
            if (bytes[i + 1] > ProbeLevel) pixels.Y++;
        }
        return pixels;
    }

    private async Task Capture(int first, int frames, string output)
    {
        if (first < 0 || frames <= 0) throw new ArgumentOutOfRangeException(nameof(first), "Expected a valid replay interval.");
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(output));
        await Advance(first);
        for (int frame = first; frame < first + frames; frame++)
        {
            await Advance(1);
            _sea.SetProcess(false);
            _spray.SpeedScale = 0;
            float clock = WaveClock();
            await SaveFrame(DrawMode.Composite, $"{output}/on-{frame:D3}.png");
            await SaveFrame(DrawMode.Suppress, $"{output}/off-{frame:D3}.png");
            if (WaveClock() != clock) throw new InvalidOperationException("The sea advanced during the A/B capture.");
            SetDrawMode(DrawMode.Composite);
            _spray.SpeedScale = 1;
            _sea.SetProcess(true);
            GD.Print($"Wavelet pair {frame} at {clock:F6} s.");
        }
    }

    private async Task SaveFrame(DrawMode mode, string path)
    {
        SetDrawMode(mode);
        await Advance(2);
        using var capture = SdrReferenceCapture.Read(Root);
        if (capture.SavePng(path) != Error.Ok) throw new IOException($"Could not write {path}.");
    }

    private void SetDrawMode(DrawMode mode) => _probe.SetShaderParameter(DrawModeUniform, (int)mode);

    private async Task Measure(bool enabled, string output)
    {
        var device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("The replay needs Forward+.");
        var rid = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        var clock = new ViewportGpuTimestamps(device, rid);
        await Advance(8);
        float firstWave = WaveClock();
        var wall = await MeasureFrames(clock);
        RenderingServer.ForceSync();
        var frames = clock.Read(TimingFrames);
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(frames);
        var gpu = frames.Select(stamp => (stamp.end - stamp.begin) / units).ToArray();
        var report = new { enabled, width = Root.Size.X, height = Root.Size.Y, firstWave, finalWave = WaveClock(),
            gpu = Percentiles(gpu), wall = Percentiles(wall), gpu_ms = gpu, wall_ms = wall };
        File.WriteAllText(output, JsonSerializer.Serialize(report));
        GD.Print($"Wavelet splashes {enabled}, wave {firstWave:F3}–{WaveClock():F3}, root GPU {report.gpu}, wall {report.wall} ms.");
    }

    private async Task<double[]> MeasureFrames(ViewportGpuTimestamps clock)
    {
        var wall = new double[TimingFrames];
        long last = Stopwatch.GetTimestamp();
        for (int i = 0; i < wall.Length; i++)
        {
            await Advance(1);
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
            last = now;
            clock.Poll();
        }
        return wall;
    }

    private static object Percentiles(double[] values)
    {
        var sorted = values.Order().ToArray();
        double At(double quantile) => sorted[(int)Math.Ceiling(sorted.Length * quantile) - 1];
        return new { n = sorted.Length, p50 = At(0.5), p95 = At(0.95), p99 = At(0.99) };
    }

    private float WaveClock() => _water.GetShaderParameter("wave_clock").AsSingle();

    private async Task Advance(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
