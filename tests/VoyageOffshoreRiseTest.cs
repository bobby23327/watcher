using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;
using Watcher.Domain.Weather;

public partial class VoyageOffshoreRiseTest : AsyncSceneTest
{
    private const float ZeroToleranceMeters = 0.001f;
    private const float ParityToleranceMeters = 0.01f;

    protected override async Task RunTest()
    {
        var chart = ResourceLoader.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidOperationException($"Missing chart at {VoyageChart.ManifestPath}.");
        var visit = StationCameraFixture.Create();
        Root.AddChild(visit);
        await ToSignal(this, SignalName.ProcessFrame);

        var weather = visit.Station.Ocean;
        var sea = weather.Sea;
        sea.EnableVoyage();
        await ToSignal(this, SignalName.ProcessFrame);

        VerifyProtectionCoverage(sea, chart);
        GD.Print("[VoyageOffshoreRiseTest] 1/5 protection coverage OK");
        VerifyAdaptiveSlopeAndFullSeaRise(sea, chart);
        GD.Print("[VoyageOffshoreRiseTest] 2/5 adaptive slope & full sea rise OK");
        VerifyOriginRebaseContinuity(sea);
        GD.Print("[VoyageOffshoreRiseTest] 3/5 origin rebase OK");
        await VerifyTimeEscalationAndHorizonSync(weather, sea);
        GD.Print("[VoyageOffshoreRiseTest] 4/5 time escalation & horizon sync OK");
        if (RenderingServer.GetRenderingDevice() != null)
            await VerifyGpuShaderParity(sea, chart);
        GD.Print("[VoyageOffshoreRiseTest] 5/5 GPU parity OK");
        if (RenderingServer.GetRenderingDevice() != null && Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0)
            await CaptureVisualProof(visit, weather, sea);
        if (RenderingServer.GetRenderingDevice() != null && Array.IndexOf(OS.GetCmdlineUserArgs(), "--bench") >= 0)
            await BenchmarkOffshoreRiseAB(visit, weather, sea);

        visit.QueueFree();
        await ToSignal(visit, Node.SignalName.TreeExited);
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        GD.Print("Voyage offshore rise checks passed.");
        Quit();
    }

    private static void VerifyProtectionCoverage(Ocean sea, VoyageChartDefinition chart)
    {
        // 6 islands (WATCH & LEGACY have secondary islands -> 8 capsules) + 10 megastructures = 18 zones.
        Require(sea.VoyageOffshoreRiseZoneCount == 18,
            $"Expected 18 offshore rise protection zones (6 islands + 10 megastructures), got {sea.VoyageOffshoreRiseZoneCount}.");

        foreach (float rise in new[] { 24f, 60f })
        {
            sea.SetOffshoreRise(rise);

            // Every island landing, mooring, and shoreline point must flatten to 0 m.
            foreach (var coast in chart.Coasts)
            {
                RequireZeroAtChart(sea, new(coast.Landing.X, coast.Landing.Z), $"island {coast.Id} landing (rise={rise})");
                RequireZeroAtChart(sea, new(coast.Mooring.X, coast.Mooring.Z), $"island {coast.Id} mooring (rise={rise})");
                foreach (var vertex in coast.Shoreline)
                    RequireZeroAtChart(sea, coast.Center + vertex, $"island {coast.Id} shoreline (rise={rise})");
                foreach (var vertex in coast.SecondaryShoreline)
                    RequireZeroAtChart(sea, coast.Center + vertex, $"island {coast.Id} secondary shoreline (rise={rise})");
            }

            // All 10 megastructures flatten to 0 m (center and corners); all 12 reefs do NOT flatten.
            int megastructureCount = 0;
            int reefCount = 0;
            foreach (var placement in chart.ObstacleLayout.Placements)
            {
                var obstacle = placement.Resolve(chart.Bounds);
                if (obstacle.IsMegastructure)
                {
                    megastructureCount++;
                    RequireZeroAtChart(sea, obstacle.Center, $"megastructure {obstacle.Id} center (rise={rise})");
                    Vector2 h = obstacle.HalfSize;
                    foreach (Vector2 corner in new[] { new Vector2(h.X, h.Y), new(-h.X, h.Y), new(h.X, -h.Y), new(-h.X, -h.Y) })
                        RequireZeroAtChart(sea, obstacle.ToChart(corner), $"megastructure {obstacle.Id} corner (rise={rise})");
                }
                else
                {
                    reefCount++;
                    float reefRise = sea.OffshoreRiseAtChart(obstacle.Center);
                    Require(reefRise > rise * 0.95f,
                        $"Natural reef {obstacle.Id} at {obstacle.Center} should remain in raised sea (got {reefRise:F2} m vs {rise:F2} m).");
                }
            }
            Require(megastructureCount == 10 && reefCount == 12,
                $"Expected 10 megastructures and 12 reefs, got {megastructureCount} and {reefCount}.");
        }
    }

    private static void VerifyAdaptiveSlopeAndFullSeaRise(Ocean sea, VoyageChartDefinition chart)
    {
        Vector2[] farOpenWater =
        [
            new(0f, -4000f),
            new(0f, 4200f),
            new(4500f, 0f),
            new(-3800f, -1500f),
            new(2600f, 2600f),
        ];

        float previousWidth = 0f;
        foreach (float rise in new[] { 6f, 18f, 36f, 60f })
        {
            sea.SetOffshoreRise(0f);
            float[] flatSamples = new float[farOpenWater.Length];
            for (int i = 0; i < farOpenWater.Length; i++)
                flatSamples[i] = sea.SampleVoyageHeight(farOpenWater[i]);

            sea.SetOffshoreRise(rise);
            float width = sea.OffshoreRiseTransitionWidthMeters;
            Require(width >= OffshoreRiseField.MinTransitionWidthMeters && width >= previousWidth,
                $"Adaptive transition width failed to expand monotonically at rise={rise}: {previousWidth} -> {width}.");
            previousWidth = width;

            for (int i = 0; i < farOpenWater.Length; i++)
            {
                float delta = sea.SampleVoyageHeight(farOpenWater[i]) - flatSamples[i];
                Require(Mathf.Abs(delta - rise) < 0.05f,
                    $"Open water at {farOpenWater[i]} rose by {delta:F3} m instead of {rise:F3} m.");
            }

            // Sweep outward south from WATCH island and verify maximum realized slope stays within 9 deg cap.
            float maxSlope = 0f;
            const float step = 4f;
            for (float z = 60f; z <= 1200f; z += step)
            {
                float h0 = sea.OffshoreRiseAtChart(new(0f, z));
                float h1 = sea.OffshoreRiseAtChart(new(0f, z + step));
                maxSlope = Mathf.Max(maxSlope, Mathf.Abs(h1 - h0) / step);
            }
            Require(maxSlope <= OffshoreRiseField.MaxSlopeTan + 0.002f,
                $"South WATCH slope {maxSlope:F4} exceeded cap {OffshoreRiseField.MaxSlopeTan:F4} at rise={rise} m.");
        }
    }

    private static void VerifyOriginRebaseContinuity(Ocean sea)
    {
        sea.SetOffshoreRise(28f);
        Vector2 chartPoint = new(535f, 1020f); // on transition ramp south of platform-01
        float beforeChart = sea.OffshoreRiseAtChart(chartPoint);
        float beforeWorld = sea.OffshoreRiseAtWorld(chartPoint);
        Require(beforeChart > 0.5f && beforeChart < 27.5f,
            $"Expected mid-ramp sample near platform-01, got {beforeChart:F2} m.");
        Require(Mathf.Abs(beforeChart - beforeWorld) < ZeroToleranceMeters,
            $"Before rebase chart ({beforeChart}) and world ({beforeWorld}) rise differed.");

        Vector2 origin = new(-1200f, 1600f);
        sea.SetVoyageOrigin(origin);
        float afterWorld = sea.OffshoreRiseAtWorld(chartPoint - origin);
        Require(Mathf.Abs(afterWorld - beforeChart) < ZeroToleranceMeters,
            $"After rebase world rise ({afterWorld}) diverged from chart rise ({beforeChart}).");
        sea.SetVoyageOrigin(Vector2.Zero);
    }

    private async Task VerifyTimeEscalationAndHorizonSync(Weather weather, Ocean sea)
    {
        weather.ClearOffshoreRiseOverride();
        weather.SetBaselineEscalation(StormEscalationProfile.Evacuation);
        await ToSignal(this, SignalName.ProcessFrame);

        weather.Clock.RestoreVoyageClock(12.0, 0d);
        weather.RefreshBaselineEscalation();
        await ToSignal(this, SignalName.ProcessFrame);
        Require(Mathf.Abs(weather.OffshoreRiseMeters) < ZeroToleranceMeters,
            $"Expected 0 m offshore rise at t=0s, got {weather.OffshoreRiseMeters}.");

        weather.Clock.RestoreVoyageClock(12.0, 540d);
        weather.RefreshBaselineEscalation();
        await ToSignal(this, SignalName.ProcessFrame);
        float midRise = weather.OffshoreRiseMeters;
        Require(midRise > 6f && midRise < StormEscalationProfile.DefaultPeakOffshoreRiseMeters,
            $"Expected mid-campaign rise at t=540s, got {midRise:F2} m.");

        weather.Clock.RestoreVoyageClock(12.0, StormEscalationProfile.DefaultRampDurationSeconds);
        weather.RefreshBaselineEscalation();
        await ToSignal(this, SignalName.ProcessFrame);
        Require(Mathf.Abs(weather.OffshoreRiseMeters - StormEscalationProfile.DefaultPeakOffshoreRiseMeters) < 0.01f,
            $"Expected peak rise {StormEscalationProfile.DefaultPeakOffshoreRiseMeters} m at ramp end, got {weather.OffshoreRiseMeters:F2} m.");

        // Check maritime_sea_level_km reflects TideLevel + OffshoreRiseMeters.
        float expectedKm = (sea.GlobalPosition.Y + sea.TideLevel + weather.OffshoreRiseMeters) * 0.001f;
        float publishedKm = ((ShaderMaterial)sea.MaterialOverride).GetShaderParameter("maritime_sea_level_km").AsSingle();
        Require(Mathf.Abs(publishedKm - expectedKm) < 0.0005f,
            $"Far sea horizon level ({publishedKm:F5} km) did not include offshore rise ({expectedKm:F5} km).");

        // Manual override pins rise across updates; clearing override restores time-driven rise.
        weather.SetOffshoreRise(42f);
        weather.Clock.RestoreVoyageClock(12.0, 300d);
        weather.RefreshBaselineEscalation();
        await ToSignal(this, SignalName.ProcessFrame);
        Require(Mathf.Abs(weather.OffshoreRiseMeters - 42f) < ZeroToleranceMeters && weather.OffshoreRiseOverridden,
            $"Manual override failed to hold 42 m, got {weather.OffshoreRiseMeters:F2} m.");

        weather.ClearOffshoreRiseOverride();
        await ToSignal(this, SignalName.ProcessFrame);
        float expectedAt300 = StormEscalationProfile.Evacuation.Evaluate(300d).MinOffshoreRiseMeters;
        Require(Mathf.Abs(weather.OffshoreRiseMeters - expectedAt300) < 0.02f && !weather.OffshoreRiseOverridden,
            $"Clearing override did not restore auto rise {expectedAt300:F2} m, got {weather.OffshoreRiseMeters:F2} m.");

        weather.ClearBaselineEscalation();
        await ToSignal(this, SignalName.ProcessFrame);
        Require(Mathf.Abs(weather.OffshoreRiseMeters) < ZeroToleranceMeters,
            $"Clearing baseline escalation in voyage mode should reset offshore rise to 0 m, got {weather.OffshoreRiseMeters:F2} m.");
    }

    private async Task VerifyGpuShaderParity(Ocean sea, VoyageChartDefinition chart)
    {
        const float rise = 32f;
        sea.SetVoyageOrigin(new(-640f, 480f));
        sea.SetOffshoreRise(rise);
        var water = (ShaderMaterial)sea.MaterialOverride;

        var probes = new List<Vector2>
        {
            new(-42f, 55.2f),       // WATCH mooring (0 m)
            new(0f, 260f),          // WATCH south ramp
            new(0f, 1660f),         // Kittiwake center (0 m)
            new(535f, 832f),        // platform-01 center (0 m)
            new(535f, 1020f),       // platform-01 south ramp
            new(-4593f, -4499f),    // bridge-01 center (0 m)
            new(-4593f, -4300f),    // bridge-01 flank ramp
            new(913f, 7570f),       // basalt-arch-01 reef (full rise)
            new(3500f, -2500f),     // open sea (full rise)
        };

        var view = new SubViewport
        {
            Size = new Vector2I(probes.Count, 1),
            Disable3D = true,
            UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        Root.AddChild(view);

        var probeTexData = new float[probes.Count * 4];
        Vector2 origin = sea.VoyageOriginOffset;
        for (int i = 0; i < probes.Count; i++)
        {
            // Shader takes coast_xz; with identity station pose coast_xz = chart_xz - voyage_origin.
            Vector2 coast = sea.ToCoastXZ(probes[i] - origin);
            probeTexData[i * 4] = coast.X;
            probeTexData[i * 4 + 1] = coast.Y;
        }
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(probeTexData.AsSpan()).ToArray();
        using var probeImg = Image.CreateFromData(probes.Count, 1, false, Image.Format.Rgbaf, bytes);
        using var probeTex = ImageTexture.CreateFromImage(probeImg);

        using var shader = new Shader
        {
            Code = """
                shader_type canvas_item;
                #include "res://world/weather/ocean_surface.gdshaderinc"
                uniform sampler2D probe_points : filter_nearest, repeat_disable;
                void fragment() {
                    int idx = int(floor(FRAGCOORD.x));
                    vec2 coast_xz = texelFetch(probe_points, ivec2(idx, 0), 0).xy;
                    vec3 surf = offshore_surface(coast_xz);
                    COLOR = vec4(surf.x, surf.y, surf.z, 1.0);
                }
                """
        };
        using var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("probe_points", probeTex);
        foreach (string name in new[]
        {
            "voyage_open_water", "offshore_rise_m", "hill_chart_axes", "hill_chart_offset",
            "voyage_rise_zones", "voyage_rise_zone_count", "voyage_rise_profile",
            "coastal_bed", "coastal_grid"
        })
        {
            using var val = water.GetShaderParameter(name);
            material.SetShaderParameter(name, val);
        }

        view.AddChild(new ColorRect { Size = view.Size, Material = material });
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

        using var img = view.GetTexture().GetImage();
        float maxError = 0f;
        for (int i = 0; i < probes.Count; i++)
        {
            Color pixel = img.GetPixel(i, 0);
            float expected = sea.OffshoreRiseAtChart(probes[i]);
            float error = Mathf.Abs(pixel.R - expected);
            maxError = Mathf.Max(maxError, error);
            Require(error <= ParityToleranceMeters,
                $"GPU/CPU offshore rise mismatch at probe {i} ({probes[i]}): gpu={pixel.R:F4} m, cpu={expected:F4} m.");
            float slopeMag = Mathf.Sqrt(pixel.G * pixel.G + pixel.B * pixel.B);
            Require(slopeMag <= OffshoreRiseField.MaxSlopeTan + 0.002f,
                $"GPU slope {slopeMag:F4} exceeded cap {OffshoreRiseField.MaxSlopeTan:F4} at probe {i}.");
        }
        GD.Print($"GPU/CPU voyage offshore rise parity max error: {maxError:F6} m across {probes.Count} probes.");
        view.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.ProcessFrame);
        sea.SetVoyageOrigin(Vector2.Zero);
    }

    private async Task CaptureVisualProof(Node visit, Weather weather, Ocean sea)
    {
        Root.HdrOutputRequested = false;
        var outDir = ProjectSettings.GlobalizePath("res://.godot/offshore-rise-qa");
        System.IO.Directory.CreateDirectory(outDir);
        using var daylight = weather.Clock.BeginStoryTimeHold(new TimeOnly(14, 30));
        var cam = new Camera3D { Far = 2400f, Fov = 68f };
        visit.AddChild(cam);
        cam.MakeCurrent();
        weather.SetOffshoreRise(24f);
        sea.SetVoyageOrigin(Vector2.Zero);
        await ToSignal(this, SignalName.ProcessFrame);
        float openSeaY = Mathf.Max(
            sea.SampleRenderedHeight(new(0f, 900f)),
            sea.MeanVoyageSurfaceLevelAtChart(new(0f, 900f)));

        (string Name, Vector3 Eye, Vector3 Target)[] shots =
        [
            ("01_watch_basin_24m.png", new(-35f, 12f, 45f), new(-35f, 18f, 380f)),
            ("02_watch_aerial_slope_24m.png", new(-40f, 120f, -60f), new(120f, 12f, 360f)),
            ("03_open_sea_horizon_24m.png", new(0f, openSeaY + 14f, 900f), new(0f, openSeaY + 10f, 1700f)),
            ("04_platform01_basin_24m.png", new(535f, 125f, 480f), new(535f, 6f, 880f)),
        ];

        foreach (var (name, eye, target) in shots)
        {
            cam.LookAtFromPosition(eye, target, Vector3.Up);
            for (int f = 0; f < 12; f++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var img = SdrReferenceCapture.Read(Root);
            img.SavePng(System.IO.Path.Combine(outDir, name));
        }
        cam.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print($"Saved offshore rise visual captures to {outDir}.");
    }

    private async Task BenchmarkOffshoreRiseAB(Node visit, Weather weather, Ocean sea)
    {
        var cam = new Camera3D { Far = 2400f, Fov = 68f };
        visit.AddChild(cam);
        cam.MakeCurrent();
        sea.SetVoyageOrigin(Vector2.Zero);
        cam.LookAtFromPosition(new(-40f, 42f, 260f), new(120f, 18f, 900f), Vector3.Up);
        var vp = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);

        (string Label, float Rise, bool MatchCameraHeight)[] cases =
        [
            ("A1_matched_0m", 0f, true), ("B1_matched_24m", 24f, true),
            ("B2_matched_24m", 24f, true), ("A2_matched_0m", 0f, true),
            ("C_matched_60m", 60f, true), ("D_slope_24m", 24f, false),
        ];
        foreach (var (label, rise, matchHeight) in cases)
        {
            weather.SetOffshoreRise(rise);
            if (matchHeight)
                cam.LookAtFromPosition(new(0f, 34f + rise, 900f), new(0f, 20f + rise, 1500f), Vector3.Up);
            else
                cam.LookAtFromPosition(new(-40f, 42f, 260f), new(120f, 18f, 900f), Vector3.Up);
            for (int w = 0; w < 45; w++) await ToSignal(this, SignalName.ProcessFrame);
            var frameMs = new double[180];
            var gpuMs = new double[180];
            var cpuMs = new double[180];
            ulong last = Time.GetTicksUsec();
            for (int i = 0; i < frameMs.Length; i++)
            {
                await ToSignal(this, SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                frameMs[i] = (now - last) * 0.001;
                last = now;
                gpuMs[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
                cpuMs[i] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
            }
            Array.Sort(frameMs); Array.Sort(gpuMs); Array.Sort(cpuMs);
            int p50 = frameMs.Length / 2, p95 = (int)(frameMs.Length * 0.95);
            GD.Print($"OFFSHORE_RISE_BENCH {label} rise={rise:F1}m frame_p50={frameMs[p50]:F3}ms frame_p95={frameMs[p95]:F3}ms gpu_p50={gpuMs[p50]:F3}ms gpu_p95={gpuMs[p95]:F3}ms cpu_p50={cpuMs[p50]:F3}ms cpu_p95={cpuMs[p95]:F3}ms");
        }
        cam.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void RequireZeroAtChart(Ocean sea, Vector2 chartPoint, string label)
    {
        float value = sea.OffshoreRiseAtChart(chartPoint);
        Require(Mathf.Abs(value) <= ZeroToleranceMeters, $"Expected 0 m offshore rise at {label} ({chartPoint}), got {value:F4} m.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
