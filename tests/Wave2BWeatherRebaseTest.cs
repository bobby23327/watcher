using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class Wave2BWeatherRebaseTest : AsyncSceneTest
{
    private static readonly Vector2 StartOrigin = new(20_480f, -4096f);
    private static readonly Vector2 Rebase = new(1024f, 0f);
    private static readonly Vector3 Eye = new(1024f, 16f, 512f);
    private const float ToKm = 0.001f;
    private const float Epsilon = 0.00002f;
    private const int ProbeSamples = 24;
    private const string CloudProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/maritime_cloud_density.gdshaderinc"
        uniform vec3 eye_m;
        void fragment() {
            float i = floor(FRAGCOORD.x);
            vec3 eye = eye_m * KM_PER_METRE;
            vec3 ray = normalize(vec3(0.7, 0.01 + 0.008 * i, 0.87 - 0.035 * i));
            vec2 shell = cloud_ray_segment(eye, ray, cumulus_heights_km(), CLOUD_RANGE_KM);
            vec2 drift = cloud_drift_km();
            vec3 point = cloud_sample_position(eye, ray, 3.0 + 0.20 * i, drift);
            float density = erode_cloud_edge(point, drift, cloud_density(point, drift));
            COLOR = vec4(point.y * 0.2, shell.y * 0.02, density, 1.0);
        }
        """;
    private const string WaterlineProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/rain_field/rain_field.gdshaderinc"
        uniform float probe_height;
        void fragment() {
            vec3 eye = vec3(0.0, probe_height, 0.0);
            vec2 span = rain_field_trace_span(eye, vec3(0.0, 0.0, 1.0), 1.0, 100.0);
            COLOR = vec4(float(span.y > span.x), rain_field_extinction(eye) * 100.0, 0.0, 1.0);
        }
        """;
    private const string RainBandProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/rain_bands.gdshaderinc"
        uniform vec3 eye_m;
        void fragment() {
            vec3 where = eye_m + vec3(3.0 * FRAGCOORD.x, 0.0, -FRAGCOORD.x);
            vec2 foot = rain_band_foot(where);
            COLOR = vec4(fract(foot * 0.001), rain_band_density(where), 1.0);
        }
        """;
    private const string ShelfProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/fog/shelf_mist_density.gdshaderinc"
        void fragment() {
            float x = FRAGCOORD.x < 1.0 ? 0.0 : (FRAGCOORD.x < 2.0 ? 55.0 : 100.0);
            float level = shelf_water_level(vec3(x, 0.0, 0.0));
            COLOR = vec4((level + 1.0) / 25.0, 0.0, 0.0, 1.0);
        }
        """;

    private readonly record struct Coordinates(Vector2 Chart, Vector2 Wind, Vector3 Cloud, Vector2 Rain);

    protected override async Task RunTest()
    {
        VerifyAuroraClock();
        VerifyAuroraPeaks();
        var weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        Root.AddChild(weather);
        weather.SetProcess(false);
        var air = weather.GetNode<MaritimeLight>("MaritimeAir");
        VerifyLightning(air);
        VerifyRoofVisibility(weather);
        VerifyDryOverride(weather, air.Clouds);
        await VerifyRebase(weather, air.Clouds);
        weather.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await VerifyWaterline();
            await VerifyShelfWaterline();
            await VerifyPuddlePause();
        }
        GD.Print("Wave 2-B cloud and rain rebase, lightning, shelter, aurora and waterline checks passed.");
        Quit();
    }

    private async Task VerifyRebase(Weather weather, ShaderMaterial sky)
    {
        weather.Sea.EnableVoyage();
        weather.SetVoyageOrigin(StartOrigin);
        weather.SetRainOverride(30f);
        weather._Process(20d);
        weather.Rain.Follow(Eye, 3f);
        var before = ReadCoordinates(weather, sky, Eye);
        bool graphical = RenderingServer.GetRenderingDevice() != null;
        var clouds = graphical ? CreateProbe(CloudProbe, out _) : null;
        var bands = graphical ? CreateProbe(RainBandProbe, out _) : null;
        using var firstClouds = clouds == null ? null : await ReadClouds(clouds, sky, Eye);
        using var firstBands = bands == null ? null : await ReadBands(bands, weather.Rain, Eye);
        weather.SetVoyageOrigin(StartOrigin + Rebase);
        var localEye = Eye - new Vector3(Rebase.X, 0f, Rebase.Y);
        var after = ReadCoordinates(weather, sky, localEye);
        Require(before.Chart.DistanceTo(after.Chart) < Epsilon && before.Wind.DistanceTo(after.Wind) < Epsilon,
            "Rebase changed the published chart position or wind advection.");
        Require(before.Cloud.DistanceTo(after.Cloud) < Epsilon && before.Rain.DistanceTo(after.Rain) < 0.005f,
            "Rebase changed curved cloud altitude, sample position or rain-band coordinates.");
        if (clouds != null) await CompareClouds(clouds, firstClouds, sky, localEye);
        if (bands != null) await CompareRainBands(bands, firstBands, weather.Rain, localEye);
        GD.Print($"Fixed chart ray retained cloud height {after.Cloud.Y * 1000f:F3} m and rain-band foot {after.Rain} across 1,024 m.");
    }

    private static void VerifyDryOverride(Weather weather, ShaderMaterial sky)
    {
        weather.SetRainOverride(40f);
        weather._Process(0d);
        var sea = (ShaderMaterial)weather.Sea.MaterialOverride;
        using var wet = sea.GetShaderParameter("sea_rain_map_active");
        Require(wet.AsSingle() > 0f, "The wet control did not activate the ocean rain mask.");
        weather.SetRainOverride(0f);
        using var enabled = sky.GetShaderParameter("legacy_precipitation_enabled");
        using var dry = sea.GetShaderParameter("sea_rain_map_active");
        Require(!enabled.AsBool() && dry.AsSingle() == 0f && !weather.Rain.Emitting,
            "A dry override left a legacy rain layer enabled.");
    }

    private static Coordinates ReadCoordinates(Weather weather, ShaderMaterial sky, Vector3 eye)
    {
        const float CloudRadiusKm = 300f;
        var drift = ReadVector(sky, "cloud_drift");
        var origin = ReadVector(sky, "cloud_chart_origin_km");
        var chart = new Vector2(eye.X, eye.Z) * ToKm + origin;
        var wind = drift + origin;
        var along = chart + new Vector2(0.9f, 0.44f) * 8f;
        float height = eye.Y * ToKm + 0.029f * 8f;
        float radius = CloudRadiusKm + height;
        float altitude = height + along.LengthSquared() / (Mathf.Sqrt(radius * radius + along.LengthSquared()) + radius);
        var cloud = new Vector3(along.X - wind.X, altitude, along.Y - wind.Y);
        var rain = new Vector2(eye.X, eye.Z) + weather.Conditions.Velocity * (eye.Y / Weather.RainFallSpeed) - weather.Rain.BandDrift;
        return new(chart, wind, cloud, rain);
    }

    private async Task CompareClouds(SubViewport probe, Image first, ShaderMaterial sky, Vector3 eye)
    {
        using var second = await ReadClouds(probe, sky, eye);
        float peakDensity = 0f;
        for (int x = 0; x < ProbeSamples; x++)
        {
            var a = first.GetPixel(x, 0);
            var b = second.GetPixel(x, 0);
            Require(Mathf.Abs(a.R - b.R) < 0.002f && Mathf.Abs(a.G - b.G) < 0.002f && Mathf.Abs(a.B - b.B) < 0.002f,
                $"Rebase changed the actual cloud shader at ray {x} from {a} to {b}.");
            peakDensity = Mathf.Max(peakDensity, a.B);
        }
        Require(peakDensity > 0.01f, "The cloud shader probe did not sample a cloud.");
        probe.Free();
        GD.Print($"Matched shader shell bounds, altitude and density for {ProbeSamples} fixed chart rays.");
    }

    private async Task<Image> ReadClouds(SubViewport view, ShaderMaterial sky, Vector3 eye)
    {
        var material = (ShaderMaterial)view.GetChild<ColorRect>(0).Material;
        foreach (string name in new[] { "vapor", "billows", "pouch_field", "cloud_chart_origin_km", "cloud_drift", "cloud_clock" })
        {
            using var value = sky.GetShaderParameter(name);
            material.SetShaderParameter(name, value);
        }
        material.SetShaderParameter("squall", 1f);
        material.SetShaderParameter("eye_m", eye);
        return await ReadProbe(view);
    }

    private async Task<Image> ReadBands(SubViewport view, LayeredRain rain, Vector3 eye)
    {
        var source = (ShaderMaterial)rain.GetNode<FogVolume>("DistantCurtain").Material;
        var material = (ShaderMaterial)view.GetChild<ColorRect>(0).Material;
        foreach (string name in new[] { "rain_noise", "rain_slope", "band_drift", "band_seconds" })
        {
            using var value = source.GetShaderParameter(name);
            material.SetShaderParameter(name, value);
        }
        material.SetShaderParameter("eye_m", eye);
        return await ReadProbe(view);
    }

    private async Task CompareRainBands(SubViewport view, Image first, LayeredRain rain, Vector3 eye)
    {
        using var second = await ReadBands(view, rain, eye);
        for (int x = 0; x < ProbeSamples; x++)
            Require(first.GetPixel(x, 0).IsEqualApprox(second.GetPixel(x, 0)), $"Rain-band shader changed at probe {x}.");
        view.QueueFree();
    }

    private async Task VerifyWaterline()
    {
        var view = CreateProbe(WaterlineProbe, out var material);
        var publisher = new RainFieldMaterials();
        publisher.Bind(material);
        await CheckWaterline(view, material, publisher, -0.9f, -0.5f, true);
        await CheckWaterline(view, material, publisher, -0.9f, -1f, false);
        await CheckWaterline(view, material, publisher, 23.1f, 23f, false);
        await CheckWaterline(view, material, publisher, 23.1f, 23.3f, true);
        publisher.Clear();
        view.Free();
    }

    private async Task VerifyShelfWaterline()
    {
        var view = CreateProbe(ShelfProbe, out var material);
        using var zoneImage = Image.CreateEmpty(1, 2, false, Image.Format.Rgbaf);
        zoneImage.SetPixel(0, 0, new Color(0f, 0f, 1f, 0f));
        zoneImage.SetPixel(0, 1, new Color(0f, 0f, 10f, 10f));
        using var zones = ImageTexture.CreateFromImage(zoneImage);
        material.SetShaderParameter("voyage_open_water", true);
        material.SetShaderParameter("offshore_rise_m", 24f);
        material.SetShaderParameter("voyage_rise_zones", zones);
        material.SetShaderParameter("voyage_rise_zone_count", 1);
        material.SetShaderParameter("voyage_rise_profile", new Vector2(90f, 12.6f));
        material.SetShaderParameter("shelf_sea_level", 11.1f);
        material.SetShaderParameter("shelf_observer_rise", 12f);
        using var image = await ReadProbe(view);
        float[] levels = [-0.9f, 11.1f, 23.1f];
        for (int x = 0; x < levels.Length; x++)
            Require(Mathf.Abs(image.GetPixel(x, 0).R * 25f - 1f - levels[x]) < 0.05f,
                $"Shelf mist waterline disagrees with the surge transition at sample {x}.");
        view.QueueFree();
    }

    private async Task VerifyPuddlePause()
    {
        var puddle = GD.Load<PackedScene>("res://world/lighting/reflections/porch_puddle.tscn").Instantiate<PorchPuddle>();
        puddle.Position = Vector3.Zero;
        var camera = new Camera3D { Position = new Vector3(0f, 1.5f, 2.8f), Current = true };
        Root.AddChild(camera);
        camera.LookAt(Vector3.Zero);
        Root.AddChild(puddle);
        var reflection = puddle.GetNode<PlanarReflection>("PlanarReflection");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(reflection.RenderTargetUpdateMode == SubViewport.UpdateMode.Always, "The live puddle did not start its capture.");
        Vector2I size = reflection.Size;
        Root.Disable3D = true;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(reflection.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled && reflection.Size == size,
            "Suspending root rendering did not freeze the puddle texture in place.");
        Root.Disable3D = false;
        Paused = true;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(reflection.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "A paused tree redrew the puddle reflection.");
        Paused = false;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(reflection.RenderTargetUpdateMode == SubViewport.UpdateMode.Always, "The first live frame did not resume the puddle.");
        puddle.QueueFree();
        camera.QueueFree();
    }

    private async Task CheckWaterline(SubViewport view, ShaderMaterial material, RainFieldMaterials publisher,
        float sea, float height, bool visible)
    {
        var field = new WeatherRainField();
        field.Begin(0f, default, sea);
        var lobe = new Vector4(0f, 0f, 5000f, 5000f);
        field.Add(new RainFieldCell(1, RainCellProfile.Supercell, Vector2.Zero, 40f, Vector2.Right, Vector2.Zero, lobe, lobe, lobe));
        publisher.Publish(field);
        material.SetShaderParameter("probe_height", height);
        using var image = await ReadProbe(view);
        var sample = image.GetPixel(0, 0);
        var cpu = field.Sample(new(0f, height, 0f));
        Require((sample.R > 0.5f) == visible && (sample.G > 0.01f) == visible && (cpu.ExtinctionPerMetre > 0f) == visible,
            $"CPU, near fog, and far HP rain do not agree at altitude {height} m and waterline {sea} m.");
    }

    private SubViewport CreateProbe(string code, out ShaderMaterial material)
    {
        material = new ShaderMaterial { Shader = new Shader { Code = code } };
        var view = new SubViewport { Size = new(ProbeSamples, 2), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        view.AddChild(new ColorRect { Size = view.Size, Material = material });
        Root.AddChild(view);
        return view;
    }

    private async Task<Image> ReadProbe(SubViewport view)
    {
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage();
    }

    private static void VerifyLightning(MaritimeLight air)
    {
        const float LiveSea = 23.1f;
        float sea = -0.9f;
        Vector2 forecast = default;
        var discharges = new StormDischarges(() => Transform3D.Identity, _ => 30f, point => { forecast = point; return sea; });
        discharges.Reseed(311, new(1f, LightningTerminal.Sea, new(0f, 0.1f), new(120f, 130f)));
        discharges.UpdateForecast(WeatherPreset.Squall, 1f, Vector2.Zero, null, 1f, 0d);
        var expectedFoot = forecast;
        sea = LiveSea;
        discharges.TriggerStrike(WeatherPreset.Squall, 1f, Vector2.Zero);
        var strike = discharges.Strike;
        Require(strike.ReachesSea && strike.End == new Vector3(expectedFoot.X, LiveSea, expectedFoot.Y),
            "The warned strike missed its forecast footprint or used stale sea height.");
        air.IlluminateDischarge(strike, new(1f, 1f, 1f, 1f));
        var bolt = air.GetNode<LightningChannel>("LightningChannel");
        var light = air.GetNode<OmniLight3D>("ChannelLight");
        var segment = bolt.Multimesh.GetInstanceTransform(0);
        discharges.Rebase(new(-1024f, 0f, 0f));
        var rebased = discharges.Strike;
        air.RebaseDischarge(rebased);
        Require(rebased.Number == strike.Number && bolt.Multimesh.GetInstanceTransform(0) == segment && bolt.GlobalPosition == rebased.Cloud,
            "The active bolt did not preserve its serial and local segments while rebasing.");
        Require(light.GlobalPosition.IsEqualApprox(rebased.End.Lerp(rebased.Cloud, 0.085f)), "The channel light stayed behind.");
    }

    private static void VerifyRoofVisibility(Weather weather)
    {
        var parent = new Node3D();
        var roof = new MeshInstance3D { Mesh = new BoxMesh() };
        parent.AddChild(roof);
        weather.AddChild(parent);
        using (var capture = new RainDepthLayers(weather.Rain, [], []))
        {
            Require(capture.FlushChanges().Stationary, "The stationary roof was not registered.");
            capture.SynchronizeStatic();
            roof.Hide();
            Require(capture.FlushChanges().Stationary, "Hiding a stationary roof did not invalidate captured depth.");
            roof.Show();
            Require(capture.FlushChanges().Stationary, "Showing a stationary roof did not invalidate captured depth.");
            parent.Hide();
            Require(!roof.IsVisibleInTree() && capture.FlushChanges().Stationary, "Hiding the roof's parent did not invalidate captured depth.");
        }
        parent.Free();
    }

    private static void VerifyAuroraClock()
    {
        var aurora = new AuroraState();
        aurora.Advance(4095.9d);
        float before = aurora.Evaluate(47149, 0d, -0.35f, 0f, 0f).ClockSeconds;
        aurora.Advance(0.2d);
        float after = aurora.Evaluate(47149, 0d, -0.35f, 0f, 0f).ClockSeconds;
        Require(Mathf.Abs(after - before - 0.2f) < 0.001f && CloudRenderEffect.AuroraClockContinues(before, after),
            "Aurora noise time or temporal reuse broke at 4,096 seconds.");
        Require(!CloudRenderEffect.AuroraClockContinues(after, before) && !CloudRenderEffect.AuroraClockContinues(before, after + 15f),
            "Aurora history accepted a clock seek.");
    }

    private static void VerifyAuroraPeaks()
    {
        const int CycleSeconds = 2640;
        var offsets = new HashSet<int>();
        var aurora = new AuroraState();
        // Seed zero has no initial phase offset, so each interval spans exactly one geomagnetic cycle.
        for (int cycle = 0; cycle < 6; cycle++)
        {
            int peakTime = 0;
            float peak = 0f;
            for (int second = 0; second < CycleSeconds; second++)
            {
                float substorm = aurora.Evaluate(0, cycle * CycleSeconds + second, -0.35f, 0f, 0f).Substorm;
                if (substorm <= peak) continue;
                (peakTime, peak) = (second, substorm);
            }
            Require(peak > 0.939f && offsets.Add(peakTime), $"Geomagnetic cycle {cycle} reused peak offset {peakTime} s.");
        }
        GD.Print($"Six distinct geomagnetic peak offsets in seconds ({string.Join(", ", offsets)}).");
    }

    private static Vector2 ReadVector(ShaderMaterial material, StringName name)
    {
        using var value = material.GetShaderParameter(name);
        return value.AsVector2();
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
