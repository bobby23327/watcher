using Godot;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class AuroraRenderTest : AsyncSceneTest
{
    private const string WeatherScenePath = "res://world/weather/weather.tscn";
    private const string SkyScenePath = "res://world/weather/sky.tscn";
    private const string CaptureArgPrefix = "--capture=";
    private const string SkyOnlyArg = "--sky-only";
    private const string BenchmarkArg = "--benchmark";

    private readonly record struct GpuStamp(ulong Frame, ulong Cpu, ulong Begin, ulong Trace, ulong Aurora, ulong Composite, ulong Msaa);

    protected override async Task RunTest()
    {
        VerifyAuroraStateModel();
        if (RenderingServer.GetRenderingDevice() == null)
        {
            GD.Print("Aurora state tests passed (headless).");
            Quit();
            return;
        }
        if (HasArg(BenchmarkArg))
        {
            await BenchmarkAuroraGpu();
        }
        else if (HasArg(SkyOnlyArg))
        {
            await VerifySkyOnlyAurora();
            GD.Print("Aurora sky-only rendering, substorm density progression, and daytime early-out passed.");
        }
        else
        {
            await VerifyAuroraRendering();
            GD.Print("Aurora rendering, cloud occlusion, ocean reflection, and daytime early-out passed.");
        }
        Quit();
    }

    private static void VerifyAuroraStateModel()
    {
        var state = new AuroraState();
        var noon = state.Evaluate(47149, 0.0, 0.55f, 0f, 0f);
        if (noon.IsVisible || noon.EffectiveIntensity != 0f || noon.AmbientColor != Vector3.Zero)
            throw new InvalidOperationException($"Aurora must stay inactive at daytime (got {noon.EffectiveIntensity}).");

        var quietNight = state.Evaluate(47149, 0.0, -0.35f, 0f, 0f);
        if (!quietNight.IsVisible || quietNight.EffectiveIntensity < 0.20f)
            throw new InvalidOperationException($"Expected quiet northern arc at clear night (got {quietNight.EffectiveIntensity}).");

        var repeat = state.Evaluate(47149, 0.0, -0.35f, 0f, 0f);
        if (repeat != quietNight)
            throw new InvalidOperationException("Aurora automatic evaluation must be deterministic.");

        state.Advance(12.5);
        state.SetManual(1.1f, 0.9f);
        var surge = state.Evaluate(47149, 0.0, -0.35f, 0f, 0f);
        if (!surge.IsVisible || surge.Substorm < 0.85f || surge.AmbientColor.Y <= quietNight.AmbientColor.Y)
            throw new InvalidOperationException("Manual substorm override must raise intensity and emerald ambient.");

        state.SetAutomatic();
        if (state.Mode != AuroraMode.Automatic)
            throw new InvalidOperationException("Clearing manual override must restore Automatic mode.");
    }

    private async Task VerifyAuroraRendering()
    {
        string captureDir = FindCaptureDir();
        Root.Size = string.IsNullOrEmpty(captureDir) ? new Vector2I(960, 540) : new Vector2I(1280, 720);
        var weather = GD.Load<PackedScene>(WeatherScenePath).Instantiate<Weather>();
        var camera = new Camera3D { Far = 2400f, Fov = 74f };
        Root.AddChild(weather);
        Root.AddChild(camera);
        await WaitFrames(4);

        weather.Clock.SetRateMultiplier(0.0);
        weather.ReplayPreview(WeatherPreset.SeaBreeze);
        weather.Clock.SetHour(0.0);
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 34f, -120f), Vector3.Up);
        // Let SeaBreeze cloud coverage finish its first SubViewport render before invalidating sky reflection for baseline.
        await WaitFrames(6);

        // Baseline dark night with aurora forced off.
        weather.SetAuroraOverride(0f, 0f);
        await WaitFrames(20);
        using var offImage = Capture("night_off", captureDir);
        var offSky = MeanRegion(offImage, 0.2f, 0.05f, 0.8f, 0.42f);
        var offSea = MeanRegion(offImage, 0.2f, 0.68f, 0.8f, 0.95f);

        // Quiet clear-night automatic northern arc.
        weather.ClearAuroraOverride();
        await WaitFrames(24);
        using var quietImage = Capture("night_quiet_arc", captureDir);
        var quietSky = MeanRegion(quietImage, 0.2f, 0.05f, 0.8f, 0.42f);
        if (quietSky.Y <= offSky.Y + 0.005f)
            throw new InvalidOperationException($"Quiet northern arc did not brighten night sky (off={offSky}, quiet={quietSky}).");

        // Medium geomagnetic activity: denser barcode ribbons before peak storm.
        weather.SetAuroraOverride(0.70f, 0.52f);
        await WaitFrames(24);
        using var midImage = Capture("night_substorm_medium", captureDir);

        // Substorm surge looking North across open sea.
        weather.SetAuroraOverride(0.92f, 0.94f);
        await WaitFrames(28);
        using var surgeImage = Capture("night_substorm_north", captureDir);
        var surgeSky = MeanRegion(surgeImage, 0.2f, 0.05f, 0.8f, 0.42f);
        var surgeSea = MeanRegion(surgeImage, 0.2f, 0.68f, 0.8f, 0.95f);
        if (surgeSky.Y <= quietSky.Y + 0.015f)
            throw new InvalidOperationException($"Substorm aurora must expand density and glow over quiet arc (quiet={quietSky}, surge={surgeSky}).");
        // Multi-hue cool arctic aurora tints the northern reflection in glacier-aqua (G), periwinkle (B), or lilac-rose (R).
        float maxSeaLift = Mathf.Max(surgeSea.X - offSea.X, Mathf.Max(surgeSea.Y - offSea.Y, surgeSea.Z - offSea.Z));
        if (maxSeaLift <= 0.004f)
            throw new InvalidOperationException($"Ocean surface must reflect/tint with aurora (off={offSea}, surge={surgeSea}).");

        // High-elevation view looking up into overhead substorm curtains & magnetic corona rays.
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 92f, -100f), Vector3.Up);
        await WaitFrames(28);
        using var overheadImage = Capture("night_substorm_overhead", captureDir);

        // Sweeping panoramic NW/NE angles to inspect full curtain arcs without central cloud occlusion.
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(95f, 52f, -110f), Vector3.Up);
        await WaitFrames(20);
        using var neImage = Capture("night_substorm_ne", captureDir);
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(-95f, 52f, -110f), Vector3.Up);
        await WaitFrames(20);
        using var nwImage = Capture("night_substorm_nw", captureDir);

        // Real-time dynamics progression (+0s, +4s, +8s) and ProjectDefault oil-paint preview when capturing.
        if (!string.IsNullOrEmpty(captureDir))
        {
            await CaptureDynamicsAndOilPaint(weather, camera, captureDir);
        }

        // Southern sky under quiet arc must stay darker than northern sky (61°N auroral oval).
        weather.SetAuroraOverride(0.45f, 0.05f);
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 34f, 120f), Vector3.Up);
        await WaitFrames(12);
        using var southImage = Capture("night_quiet_south", captureDir);
        var southSky = MeanRegion(southImage, 0.2f, 0.05f, 0.8f, 0.42f);
        if (southSky.Y >= quietSky.Y)
            throw new InvalidOperationException($"Northern auroral arc should be brighter than southern sky (north={quietSky}, south={southSky}).");

        // Mature cloud wall occlusion (negative distance = already formed) must attenuate aurora sky.
        weather.SetAuroraOverride(1.1f, 0.92f);
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 34f, -120f), Vector3.Up);
        weather.StartCloudWall(-500f);
        await WaitFrames(16);
        using var wallImage = Capture("night_substorm_cloud_wall", captureDir);
        var wallSky = MeanRegion(wallImage, 0.2f, 0.05f, 0.8f, 0.42f);
        if (wallSky.Y >= surgeSky.Y * 0.65f)
            throw new InvalidOperationException($"Cloud wall must occlude aurora behind it (open={surgeSky}, wall={wallSky}).");

        // Daytime early-out check.
        weather.ClearCloudWall();
        weather.Clock.SetHour(12.0);
        await WaitFrames(8);
        if (weather.Aurora.IsVisible)
            throw new InvalidOperationException("Aurora must remain inactive at daytime even in manual mode.");

        GD.Print($"Aurora metrics: offSky={offSky} quietNorth={quietSky} quietSouth={southSky} surgeSky={surgeSky} wallSky={wallSky} offSea={offSea} surgeSea={surgeSea}");
    }

    private async Task CaptureDynamicsAndOilPaint(Weather weather, Camera3D camera, string captureDir)
    {
        var paint = new OilPaintEffect();
        var profile = new OilPaintProfile();
        profile.ApplyPreset(OilPaintProfile.Preset.ProjectDefault);
        paint.Apply(profile, 0f);
        try
        {
            camera.Compositor = weather.WithClouds(new Compositor { CompositorEffects = [paint] });
            weather.BindOffshorePaint(paint);
            camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(95f, 52f, -110f), Vector3.Up);
            await WaitFrames(18);
            using var paintNeT0 = Capture("oil_paint_ne_t0", captureDir);

            // Unpause environment rate briefly to verify real-time billowing folds, surges & plume shimmer.
            weather.EnvironmentRate = 1.0f;
            await WaitFrames(240); // +4.0s at 60 FPS fixed step
            using var paintNeT4 = Capture("oil_paint_ne_t4s", captureDir);
            await WaitFrames(240); // +8.0s
            using var paintNeT8 = Capture("oil_paint_ne_t8s", captureDir);
            weather.EnvironmentRate = 0.0f;

            float diff04 = MeanAbsDiff(paintNeT0, paintNeT4, 0.1f, 0.05f, 0.9f, 0.55f);
            float diff48 = MeanAbsDiff(paintNeT4, paintNeT8, 0.1f, 0.05f, 0.9f, 0.55f);
            GD.Print($"Aurora motion delta (oil-paint NE): 0->4s={diff04:F4} 4->8s={diff48:F4}");
            if (diff04 < 0.015f || diff48 < 0.015f)
                throw new InvalidOperationException($"Aurora dynamics too static over 4s steps (0->4s={diff04:F4}, 4->8s={diff48:F4}).");

            camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 92f, -100f), Vector3.Up);
            await WaitFrames(20);
            using var paintOverhead = Capture("oil_paint_overhead", captureDir);
        }
        finally
        {
            weather.EnvironmentRate = 0.0f;
            camera.Compositor = null;
            paint.ReleaseOnRenderThread();
            await WaitFrames(4);
        }
    }

    private static float MeanAbsDiff(Image a, Image b, float x0, float y0, float x1, float y1)
    {
        int sx = Mathf.Clamp((int)(a.GetWidth() * x0), 0, a.GetWidth() - 1);
        int ex = Mathf.Clamp((int)(a.GetWidth() * x1), sx + 1, a.GetWidth());
        int sy = Mathf.Clamp((int)(a.GetHeight() * y0), 0, a.GetHeight() - 1);
        int ey = Mathf.Clamp((int)(a.GetHeight() * y1), sy + 1, a.GetHeight());
        float sum = 0f;
        int count = 0;
        for (int y = sy; y < ey; y += 2)
        for (int x = sx; x < ex; x += 2)
        {
            Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
            sum += (Mathf.Abs(ca.R - cb.R) + Mathf.Abs(ca.G - cb.G) + Mathf.Abs(ca.B - cb.B)) / 3f;
            count++;
        }
        return sum / Math.Max(count, 1);
    }

    private Image Capture(string name, string captureDir)
    {
        var image = Root.GetTexture().GetImage();
        if (!string.IsNullOrEmpty(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            image.SavePng(Path.Combine(captureDir, $"{name}.png"));
        }
        return image;
    }

    private static Vector3 MeanRegion(Image image, float x0, float y0, float x1, float y1)
    {
        int sx = Mathf.Clamp((int)(image.GetWidth() * x0), 0, image.GetWidth() - 1);
        int ex = Mathf.Clamp((int)(image.GetWidth() * x1), sx + 1, image.GetWidth());
        int sy = Mathf.Clamp((int)(image.GetHeight() * y0), 0, image.GetHeight() - 1);
        int ey = Mathf.Clamp((int)(image.GetHeight() * y1), sy + 1, image.GetHeight());
        Vector3 sum = Vector3.Zero;
        int count = 0;
        for (int y = sy; y < ey; y += 2)
        for (int x = sx; x < ex; x += 2)
        {
            var c = image.GetPixel(x, y);
            sum += new Vector3(c.R, c.G, c.B);
            count++;
        }
        return sum / Math.Max(count, 1);
    }

    private async Task VerifySkyOnlyAurora()
    {
        string captureDir = FindCaptureDir();
        Root.Size = new Vector2I(1280, 720);
        var air = GD.Load<PackedScene>(SkyScenePath).Instantiate<MaritimeLight>();
        var camera = new Camera3D { Current = true, Far = 2400f, Fov = 74f };
        Root.AddChild(air);
        Root.AddChild(camera);
        await WaitFrames(4);

        var sun = new Vector3(0f, -0.35f, -0.936f).Normalized();
        var clouds = MaritimeLight.RendererFor(air.Environment)
            ?? throw new InvalidOperationException("Sky scene did not install CloudRenderEffect.");
        air.Clouds.SetShaderParameter("solar_direction", sun);
        air.Clouds.SetShaderParameter("squall", 0f);
        air.Clouds.SetShaderParameter("anomaly", 0f);
        air.Clouds.SetShaderParameter("cloud_drift", Vector2.Zero);
        air.Clouds.SetShaderParameter("cloud_clock", 10f);

        void SetAurora(float intensity, float substorm, float clock)
        {
            float ovalShift = Mathf.Lerp(-0.15f, 0.35f, substorm);
            air.Clouds.SetShaderParameter("aurora_params", new Vector4(intensity, substorm, clock, ovalShift));
            air.Clouds.SetShaderParameter("aurora_ambient", new Vector3(0.014f, 0.070f, 0.058f)
                .Lerp(new Vector3(0.044f, 0.165f, 0.138f), substorm) * intensity);
        }

        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 44f, -120f), Vector3.Up);
        SetAurora(0f, 0f, 0f);
        await WaitFrames(12);
        using var offImage = Capture("sky_off", captureDir);
        var offSky = MeanRegion(offImage, 0.15f, 0.05f, 0.85f, 0.55f);

        SetAurora(0.46f, 0.15f, 14f);
        clouds.Invalidate();
        await WaitFrames(20);
        using var quietImage = Capture("sky_quiet_sparse", captureDir);
        var quietSky = MeanRegion(quietImage, 0.15f, 0.05f, 0.85f, 0.55f);

        SetAurora(0.72f, 0.55f, 14f);
        clouds.Invalidate();
        await WaitFrames(20);
        using var midImage = Capture("sky_medium_substorm", captureDir);
        var midSky = MeanRegion(midImage, 0.15f, 0.05f, 0.85f, 0.55f);

        SetAurora(0.92f, 0.94f, 14f);
        clouds.Invalidate();
        await WaitFrames(20);
        using var denseImage = Capture("sky_dense_substorm", captureDir);
        var denseSky = MeanRegion(denseImage, 0.15f, 0.05f, 0.85f, 0.55f);

        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), new Vector3(0f, 102f, -95f), Vector3.Up);
        SetAurora(0.92f, 0.94f, 14f);
        clouds.Invalidate();
        await WaitFrames(20);
        using var overheadImage = Capture("sky_dense_overhead", captureDir);
        var upperBand = MeanRegion(overheadImage, 0.15f, 0.02f, 0.85f, 0.24f);
        var midBand = MeanRegion(overheadImage, 0.15f, 0.34f, 0.85f, 0.62f);

        if (quietSky.Y <= offSky.Y + 0.003f)
            throw new InvalidOperationException($"Quiet aurora did not brighten night sky (off={offSky}, quiet={quietSky}).");
        if (denseSky.Y <= quietSky.Y + 0.015f)
            throw new InvalidOperationException($"Dense substorm must raise aurora coverage over quiet arc (quiet={quietSky}, dense={denseSky}).");
        float upperPeak = Mathf.Max(upperBand.X, Mathf.Max(upperBand.Y, upperBand.Z));
        float midPeak = Mathf.Max(midBand.X, Mathf.Max(midBand.Y, midBand.Z));
        if (upperPeak <= offSky.Z + 0.020f || midPeak <= offSky.Z + 0.040f)
            throw new InvalidOperationException($"Multi-altitude aurora must populate both mid and lofty upper sky tiers (off={offSky}, midBand={midBand}, upperBand={upperBand}).");
        GD.Print($"Sky-only aurora metrics: off={offSky} quiet={quietSky} mid={midSky} dense={denseSky} overheadMid={midBand} overheadUpper={upperBand}");
    }

    private async Task BenchmarkAuroraGpu()
    {
        var device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Aurora benchmark requires Forward+.");
        Root.Size = new Vector2I(384, 216);
        var view = new SubViewport
        {
            Size = new Vector2I(1920, 1080), OwnWorld3D = true, UseHdr2D = true, Msaa3D = Viewport.Msaa.Msaa2X,
            Scaling3DScale = 1f, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
        };
        var camera = new Camera3D { Current = true, Fov = 74f, Far = 8000f };
        var air = GD.Load<PackedScene>(SkyScenePath).Instantiate<MaritimeLight>();
        Root.AddChild(view);
        view.AddChild(camera);
        view.AddChild(air);
        await WaitFrames(4);

        var clouds = MaritimeLight.RendererFor(air.Environment)
            ?? throw new InvalidOperationException("Sky scene did not install CloudRenderEffect.");
        air.Clouds.SetShaderParameter("solar_direction", new Vector3(0f, -0.35f, -0.936f).Normalized());
        air.Clouds.SetShaderParameter("squall", 0f);
        air.Clouds.SetShaderParameter("anomaly", 0f);
        air.Clouds.SetShaderParameter("cloud_drift", Vector2.Zero);
        air.Clouds.SetShaderParameter("cloud_clock", 10f);
        GD.Print($"Aurora GPU benchmark 1920x1080 {view.Msaa3D} {RenderingServer.GetVideoAdapterName()}");

        await MeasureAuroraCase(device, air, camera, clouds, "quiet_north", 0.46f, 0.22f, new(0f, 44f, -120f), false);
        await MeasureAuroraCase(device, air, camera, clouds, "substorm_north", 0.92f, 0.94f, new(0f, 44f, -120f), false);
        await MeasureAuroraCase(device, air, camera, clouds, "substorm_overhead", 0.92f, 0.94f, new(0f, 102f, -95f), false);
        await MeasureAuroraCase(device, air, camera, clouds, "substorm_overhead_reset", 0.92f, 0.94f, new(0f, 102f, -95f), true);
    }

    private async Task MeasureAuroraCase(RenderingDevice device, MaritimeLight air, Camera3D camera,
        CloudRenderEffect clouds, string label, float intensity, float substorm, Vector3 target, bool forceReset)
    {
        float ovalShift = Mathf.Lerp(-0.15f, 0.35f, substorm);
        air.Clouds.SetShaderParameter("aurora_params", new Vector4(intensity, substorm, 14f, ovalShift));
        air.Clouds.SetShaderParameter("aurora_ambient", new Vector3(0.014f, 0.084f, 0.080f)
            .Lerp(new Vector3(0.048f, 0.208f, 0.194f), substorm) * intensity);
        camera.LookAtFromPosition(new Vector3(0f, 18f, 0f), target, Vector3.Up);
        clouds.Invalidate();
        await WaitFrames(36);

        var samples = new ConcurrentQueue<GpuStamp>();
        ulong lastFrame = ulong.MaxValue;
        int sampleFrames = forceReset ? 40 : 120;
        var wallMs = new double[sampleFrames];
        var sw = Stopwatch.StartNew();
        clouds.CaptureGpuTimings = true;
        try
        {
            for (int i = 0; i < sampleFrames; i++)
            {
                if (forceReset) clouds.Invalidate();
                double t0 = sw.Elapsed.TotalMilliseconds;
                await ToSignal(this, SignalName.ProcessFrame);
                wallMs[i] = sw.Elapsed.TotalMilliseconds - t0;
                RenderingServer.CallOnRenderThread(Callable.From(() => CollectAuroraTimestamps(device, samples, ref lastFrame)));
            }
            for (int i = 0; i < 16; i++)
            {
                await ToSignal(this, SignalName.ProcessFrame);
                RenderingServer.CallOnRenderThread(Callable.From(() => CollectAuroraTimestamps(device, samples, ref lastFrame)));
            }
        }
        finally { clouds.CaptureGpuTimings = false; }
        ReportAuroraCase(label, samples.ToArray(), wallMs);
    }

    private static void CollectAuroraTimestamps(RenderingDevice device, ConcurrentQueue<GpuStamp> samples, ref ulong lastFrame)
    {
        ulong frame = device.GetCapturedTimestampsFrame();
        if (frame == lastFrame) return;
        lastFrame = frame;
        uint count = device.GetCapturedTimestampsCount();
        for (uint i = 0; i + 5 < count; i++)
        {
            string tag = device.GetCapturedTimestampName(i);
            if (!tag.StartsWith(CloudRenderGpu.TraceStart, StringComparison.Ordinal)) continue;
            if (device.GetCapturedTimestampName(i + 1) != CloudRenderGpu.DepthEnd
                || device.GetCapturedTimestampName(i + 2) != CloudRenderGpu.TraceEnd
                || device.GetCapturedTimestampName(i + 3) != CloudRenderGpu.AuroraEnd
                || device.GetCapturedTimestampName(i + 4) != CloudRenderGpu.CompositeEnd
                || device.GetCapturedTimestampName(i + 5) != CloudRenderGpu.MsaaEnd) continue;
            samples.Enqueue(new(frame, device.GetCapturedTimestampCpuTime(i),
                device.GetCapturedTimestampGpuTime(i), device.GetCapturedTimestampGpuTime(i + 2),
                device.GetCapturedTimestampGpuTime(i + 3), device.GetCapturedTimestampGpuTime(i + 4),
                device.GetCapturedTimestampGpuTime(i + 5)));
        }
    }

    private static void ReportAuroraCase(string label, GpuStamp[] stamps, double[] wallMs)
    {
        if (stamps.Length < 10)
            throw new InvalidOperationException($"Aurora benchmark {label} captured too few GPU timestamp frames ({stamps.Length}).");
        double ratio = (double)(stamps[^1].Begin - stamps[0].Begin) / (stamps[^1].Cpu - stamps[0].Cpu);
        double unitsPerMs = (ratio > 100 ? 1000.0 : 1.0) * 1000.0;
        double[] aurora = stamps.Select(s => (s.Aurora - s.Trace) / unitsPerMs).Order().ToArray();
        double[] total = stamps.Select(s => (s.Msaa - s.Begin) / unitsPerMs).Order().ToArray();
        double[] wall = wallMs.Order().ToArray();
        GD.Print(FormattableString.Invariant(
            $"BENCH {label} n={stamps.Length} aurora_ms p50={Pct(aurora, 0.50):F3} p95={Pct(aurora, 0.95):F3} p99={Pct(aurora, 0.99):F3} | postsky_ms p50={Pct(total, 0.50):F3} p95={Pct(total, 0.95):F3} | wall_ms p50={Pct(wall, 0.50):F3} p95={Pct(wall, 0.95):F3}"));
    }

    private static double Pct(double[] sorted, double p) => sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * p) - 1, 0, sorted.Length - 1)];

    private static bool HasArg(string flag)
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (string.Equals(arg, flag, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string FindCaptureDir()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith(CaptureArgPrefix, StringComparison.Ordinal))
                return ProjectSettings.GlobalizePath(arg[CaptureArgPrefix.Length..]);
        return null;
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(this, SignalName.ProcessFrame);
    }
}
