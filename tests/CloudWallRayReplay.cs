using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

public partial class CloudWallRayReplay : AsyncSceneTest
{
    private enum ProbeChannel { Trace, Transition, NightSky }
    private const float PlumeTransmissionLimit = 0.65f;
    private const float MaximumSkyStep = 0.0015f;
    private const float NightBackdropBlue = 0.023f;
    private const float MinimumNightVeilContrast = 0.002f;
    private const float NightSweepDelta = 0.0005f;
    private const float NightSweepCentre = -8f / 26f;
    private enum ExitReason { Miss, Opaque, Volume, SceneDepth, SkyRange, Budget }

    private const float SkyDepthKm = 128f;
    private const float WallRangeKm = 112f;
    private const float ReplaySeconds = 125f;
    private const float SeedPhase = 0.23f;
    private const float NoHit = -1f;
    private const float DistanceToleranceKm = 0.08f;
    private const float ClearTransmission = 0.995f;
    private const float OpaqueTransmission = 0.0055f;
    private static readonly Vector2I ProbeSize = new(4, 4);
    private static readonly Vector3 SeaEyeKm = new(0f, 0.0065f, 0f);
    private static readonly RayShot FarCrown = new("FarCrown", SeaEyeKm, new(0.04f, 0.19f, -1f), 42f);
    private static readonly RayShot[] Shots =
    [
        new("NearBank", SeaEyeKm, new(0.12f, 0.22f, -1f), 2.2f),
        new("NearGrazing", new(0f, 0.0024f, 0f), new(1f, 0.07f, -0.09f), 0.2f),
        new("FarGrazing", new(0f, 0.2f, 0f), new(1f, 0.001f, -0.115f), 6f),
        FarCrown,
        FarCrown with { Name = "FarCrownRebased", ChartOriginKm = new Vector2(16f, -12f) },
        new("CrownBreak", SeaEyeKm, new(0f, 3f, -1f), 8f),
        new("TrailingIce", new(0f, 11f, 0f), Vector3.Up, -26f),
        new("GrazingBelow", SeaEyeKm, GrazingHeading(0.119f), 20f),
        new("GrazingAbove", SeaEyeKm, GrazingHeading(0.121f), 20f),
        new("SceneDepth", SeaEyeKm, new(0f, 0.05f, -1f), 8f, 5.2f),
        new("SkyRange", SeaEyeKm, new(0f, 0.04f, -1f), 115f),
        new("AwayFromFront", SeaEyeKm, new(0f, 0.25f, 1f), 8f),
    ];

    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #define WALL_RAY_REPLAY
        #include "res://world/weather/maritime_sky.gdshaderinc"
        uniform vec3 probe_eye_km;
        uniform vec3 probe_ray;
        uniform float probe_limit_km;
        uniform int probe_channel;
        void fragment() {
            if (probe_channel == 1) {
                float optical = maritime_wall_optical_depth(probe_eye_km, probe_ray, vec2(0.0, probe_limit_km),
                        maritime_sea_level_km, cloud_wall_front);
                float entrained = cloud_wall_entrainment(probe_eye_km + probe_ray * probe_limit_km);
                COLOR = vec4(exp(-optical), entrained, wall_distant_visibility(probe_limit_km), 1.0);
            } else if (probe_channel == 2) {
                COLOR = vec4(wall_background_air(probe_eye_km, probe_ray, vec3(0.008, 0.012, 0.023)), 1.0);
            } else {
                COLOR = vec4(wall_ray_statistics(probe_eye_km, probe_ray, probe_limit_km), 1.0);
            }
        }
        """;

    private readonly record struct RayShot(string Name, Vector3 EyeKm, Vector3 Direction, float DistanceKm,
        float LimitKm = SkyDepthKm, Vector2 ChartOriginKm = default);

    private readonly record struct RayTrace(float FirstCloudKm, float Transmission, ExitReason Exit);

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length != 1) throw new ArgumentException("Use -- <output directory>.");
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Cloud wall replay requires Forward+.");
        string output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        using var shader = new Shader { Code = ProbeShader };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("billows", GD.Load<Texture3D>("res://world/weather/cloud_billows.res")
            ?? throw new InvalidOperationException("Cloud wall replay requires the production billow texture."));
        var view = CreateProbe(probe);
        var traces = await RecordRays(view, probe, Path.Combine(output, "cloud-wall-rays.csv"));
        VerifyTraces(traces);
        await VerifyFrontalTransition(view, probe);
        view.QueueFree();
        Quit();
    }

    private SubViewport CreateProbe(ShaderMaterial probe)
    {
        var view = new SubViewport { Size = ProbeSize, Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        Root.AddChild(view);
        view.AddChild(new ColorRect { Size = ProbeSize, Material = probe });
        return view;
    }

    private async Task<Dictionary<string, RayTrace>> RecordRays(SubViewport view, ShaderMaterial probe, string path)
    {
        using var csv = new StreamWriter(path);
        csv.WriteLine("shot,first_cloud_km,end_transmission,exit");
        var traces = new Dictionary<string, RayTrace>();
        foreach (var shot in Shots)
        {
            RayTrace trace = await ReadRay(view, probe, shot);
            traces.Add(shot.Name, trace);
            string row = FormattableString.Invariant($"{shot.Name},{trace.FirstCloudKm:F5},{trace.Transmission:F5},{trace.Exit}");
            csv.WriteLine(row);
            GD.Print(row);
            VerifyTrace(shot, trace);
        }
        return traces;
    }

    private async Task<RayTrace> ReadRay(SubViewport view, ShaderMaterial probe, RayShot shot)
    {
        var pixel = await ReadPixel(view, probe, shot, ProbeChannel.Trace);
        return new RayTrace(pixel.R, pixel.G, (ExitReason)Mathf.RoundToInt(pixel.B));
    }

    private async Task<Color> ReadPixel(SubViewport view, ShaderMaterial probe, RayShot shot, ProbeChannel channel)
    {
        var origin = shot.ChartOriginKm;
        probe.SetShaderParameter("probe_channel", (int)channel);
        probe.SetShaderParameter("probe_eye_km", shot.EyeKm - new Vector3(origin.X, 0f, origin.Y));
        probe.SetShaderParameter("probe_ray", shot.Direction.Normalized());
        probe.SetShaderParameter("probe_limit_km", shot.LimitKm);
        probe.SetShaderParameter("cloud_wall_front", new Vector4(0f, 1f, -shot.DistanceKm - origin.Y, 1f));
        probe.SetShaderParameter("cloud_wall_motion", new Vector4(origin.X, origin.Y, ReplaySeconds, SeedPhase));
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        if (image.GetSize() != ProbeSize || image.GetFormat() is not (Image.Format.Rgbh or Image.Format.Rgbah))
            throw new InvalidOperationException($"Expected a linear cloud wall probe, got {image.GetSize()} {image.GetFormat()}.");
        return image.GetPixel(ProbeSize.X / 2, ProbeSize.Y / 2);
    }

    private async Task VerifyFrontalTransition(SubViewport view, ShaderMaterial probe)
    {
        var clear = new RayShot("OpenAir", new Vector3(0f, 2f, 0f), Vector3.Forward, 8f, 3f);
        var middle = clear with { Name = "Fringe", LimitKm = 6f };
        var engaged = clear with { Name = "Entrained", LimitKm = 11f };
        var outside = await ReadPixel(view, probe, clear, ProbeChannel.Transition);
        var fringe = await ReadPixel(view, probe, middle, ProbeChannel.Transition);
        var inside = await ReadPixel(view, probe, engaged, ProbeChannel.Transition);
        if (outside.R < ClearTransmission || outside.G != 0f || fringe.G is <= 0f or >= 1f ||
            inside.R >= PlumeTransmissionLimit || inside.G < ClearTransmission || inside.G <= fringe.G)
            throw new InvalidOperationException($"Elevated wall transition failed: {outside}, {fringe}, {inside}.");
        var far = await ReadPixel(view, probe, clear with { LimitKm = 91f }, ProbeChannel.Transition);
        var cutoff = await ReadPixel(view, probe, clear with { LimitKm = WallRangeKm }, ProbeChannel.Transition);
        if (far.B is <= 0f or >= 1f || cutoff.B != 0f)
            throw new InvalidOperationException($"The distant wall did not fade before the ray cap: {far.B}, {cutoff.B}.");
        GD.Print($"Elevated frontal veil transmittance: {outside.R:F4}, {fringe.R:F4}, {inside.R:F4}.");
        await VerifyNightSkyContinuity(view, probe);
    }

    private async Task VerifyNightSkyContinuity(SubViewport view, ShaderMaterial probe)
    {
        probe.SetShaderParameter("solar_direction", new Vector3(0f, -0.6f, -0.8f));
        probe.SetShaderParameter("maritime_visibility_profile", new Vector4(0.003f, 0.008f, 0.022f, 0.128f));
        var shot = new RayShot("NightGrazing", SeaEyeKm, NightSweepHeading(NightSweepCentre), 8f);
        var previous = await ReadPixel(view, probe, shot, ProbeChannel.NightSky);
        var open = await ReadPixel(view, probe, shot with { Direction = NightSweepHeading(0f) }, ProbeChannel.NightSky);
        var covered = await ReadPixel(view, probe, shot with { Direction = NightSweepHeading(-0.6f) }, ProbeChannel.NightSky);
        if (Mathf.Abs(open.B - NightBackdropBlue) > MaximumSkyStep || open.B - covered.B < MinimumNightVeilContrast)
            throw new InvalidOperationException($"Night air must fade stars through the wall and keep the clear side: {open.B}, {covered.B}.");
        float maximumStep = 0f;
        for (int step = -6; step <= 6; step++)
        {
            var heading = NightSweepHeading(NightSweepCentre + step * NightSweepDelta);
            var next = await ReadPixel(view, probe, shot with { Direction = heading }, ProbeChannel.NightSky);
            if (step > -6) maximumStep = Mathf.Max(maximumStep, Mathf.Abs(previous.B - next.B));
            previous = next;
        }
        if (maximumStep > MaximumSkyStep)
            throw new InvalidOperationException($"A grazing night ray crossed a sky seam of {maximumStep:F6}.");
        GD.Print($"Night transition maximum blue step: {maximumStep:F6}.");
    }

    private static Vector3 NightSweepHeading(float z)
    {
        const float elevation = 0.015f;
        return new Vector3(Mathf.Sqrt(1f - z * z - elevation * elevation), elevation, z);
    }

    private static Vector3 GrazingHeading(float vertical)
    {
        const float approach = 0.25f;
        return new Vector3(Mathf.Sqrt(1f - vertical * vertical - approach * approach), vertical, -approach);
    }

    private static void VerifyTrace(RayShot shot, RayTrace trace)
    {
        if (!Enum.IsDefined(trace.Exit) || trace.Exit == ExitReason.Budget)
            throw new InvalidOperationException($"{shot.Name} exited before it finished the wall interval: {trace.Exit}.");
        if (trace.Transmission is not (>= 0f and <= 1f) ||
            (trace.FirstCloudKm != NoHit &&
                !(trace.FirstCloudKm >= 0f && trace.FirstCloudKm <= Math.Min(WallRangeKm, shot.LimitKm) + DistanceToleranceKm)))
            throw new InvalidOperationException($"{shot.Name} returned invalid wall optics: {trace}.");
    }

    private static void VerifyTraces(Dictionary<string, RayTrace> traces)
    {
        foreach (var name in new[] { "NearBank", "NearGrazing", "FarGrazing", "FarCrown", "GrazingBelow", "GrazingAbove" })
            if (traces[name].Exit != ExitReason.Opaque || traces[name].FirstCloudKm < 0f)
                throw new InvalidOperationException($"{name} missed the dense cloud wall: {traces[name]}.");
        if (traces["FarGrazing"].FirstCloudKm <= 24f || traces["FarCrown"].FirstCloudKm <= 24f)
            throw new InvalidOperationException("The far fixtures must exercise coarse-only tracing.");
        VerifyClear(traces["CrownBreak"], ExitReason.Volume);
        VerifyClear(traces["SceneDepth"], ExitReason.SceneDepth);
        VerifyClear(traces["SkyRange"], ExitReason.SkyRange);
        VerifyClear(traces["AwayFromFront"], ExitReason.Miss);
        var ice = traces["TrailingIce"];
        if (ice.FirstCloudKm is < 2f or > 12f || ice.Transmission is <= OpaqueTransmission or >= ClearTransmission ||
            ice.Exit != ExitReason.Volume)
            throw new InvalidOperationException($"The high trailing ice should remain translucent: {ice}.");
        if (Mathf.Abs(traces["GrazingBelow"].FirstCloudKm - traces["GrazingAbove"].FirstCloudKm) > 1f)
            throw new InvalidOperationException("The former tower angle interrupted grazing wall depth.");
        if (traces["FarCrown"] != traces["FarCrownRebased"])
            throw new InvalidOperationException("Origin shifting moved the far cloud crown.");
    }

    private static void VerifyClear(RayTrace trace, ExitReason reason)
    {
        if (trace.Exit != reason || trace.FirstCloudKm != NoHit || trace.Transmission < ClearTransmission)
            throw new InvalidOperationException($"Expected clear air through {reason}, got {trace}.");
    }
}
