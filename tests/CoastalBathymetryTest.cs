using Godot;
using System;
using System.Threading.Tasks;

public partial class CoastalBathymetryTest : AsyncSceneTest
{
    private static readonly Vector2 Channel = new(-29, 23);
    private static readonly Vector2 Sandbar = new(-10, 37);
    private static readonly Vector2 SubmergedReef = new(-29.5f, -13.5f);
    private static readonly Vector2 CliffCap = new(-48, 36);
    private const int ProfilePixels = 64;
    private const float MaxGpuDepthErrorM = 0.015f;
    private const float ProbeStepM = 1.25f;
    private const float ProbeZ = 34.25f;
    private const string ShaderSource = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/wave_particles.gdshaderinc"
        uniform float profile_start;
        uniform float profile_step;
        uniform float profile_z;
        void fragment() {
            vec2 point = vec2(profile_start + FRAGCOORD.x * profile_step, profile_z);
            float depth = coastal_bed_depth_m(point);
            COLOR = vec4(depth - BED_DEPTH_RANGE_M.x, seabed_shoaling_weight(depth), local_wind_exposure(point, vec2(0, 1)), 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        var bed = new CoastalBathymetry();
        CheckSurvey(bed);
        CheckWavePath(bed);
        CheckFetch(bed);
        if (RenderingServer.GetRenderingDevice() != null)
            await CompareGpu(bed);
        GD.Print("Surveyed coastal bathymetry and finite-depth packets passed.");
        Quit();
    }

    private static void CheckFetch(CoastalBathymetry bed)
    {
        float fromLand = bed.WindExposure(Sandbar, Vector2.Down);
        float fromSea = bed.WindExposure(Sandbar, Vector2.Up);
        GD.Print($"South cove wind exposure, blowing from land / open water: {fromLand:F2} / {fromSea:F2}.");
        if (!(fromLand + 0.25f < fromSea))
            throw new InvalidOperationException("Reversing the wind must reverse shelter at the south cove.");
        using var random = new RandomNumberGenerator();
        var ray = new WaveParticlesRay();
        random.Seed = 153;
        ray.Spawn(Vector2.Right, 0, random, WaveParticlesRay.Birth.NewWindWave, bed);
        var initial = ray.Heading;
        random.Seed = 153;
        var next = new WaveParticlesRay();
        next.Spawn(Vector2.Down, 0, random, WaveParticlesRay.Birth.NewWindWave, bed);
        if (!next.Heading.IsEqualApprox(initial.Rotated(Mathf.Pi / 2)) || ray.Heading != initial)
            throw new InvalidOperationException("Only newly generated packets should inherit the changed wind.");
    }

    private static void CheckSurvey(CoastalBathymetry bed)
    {
        var channel = bed.Sample(Channel);
        var bank = bed.Sample(Sandbar);
        var cliff = bed.Sample(CliffCap);
        var reef = bed.Sample(SubmergedReef);
        if (!(reef.X > 0 && reef.X < 2 && reef.Y > 0.95f))
            throw new InvalidOperationException("The submerged basalt must contribute its cap above the sediment bed.");
        var ocean = bed.Sample(Vector2.One * (CoastalBathymetry.HalfExtentM + 10));
        GD.Print($"Mean-water depths in channel and on sandbar: {channel.X:F2} and {bank.X:F2} m");
        if (!(channel.X > 7 && bank.X > FiniteDepthWave.MinNavigableDepthM && bank.X < 1.5f))
            throw new InvalidOperationException("The baked channel and sandbar do not match the island survey.");
        if (!(cliff.X < 0 && cliff.Y > 0.95f && bank.Y < 0.05f && ocean.X == CoastalBathymetry.OffshoreDepthM))
            throw new InvalidOperationException("The coast must distinguish exposed basalt, sand and the offshore extension.");
    }

    private static void CheckWavePath(CoastalBathymetry bed)
    {
        var shallow = ReleasePacket(bed, Sandbar);
        var deep = ReleasePacket(bed, Channel);
        GD.Print($"Local wavelength on bank / in channel: {Mathf.Tau / shallow.WaveNumbers.Y:F2} / {Mathf.Tau / deep.WaveNumbers.Y:F2} m");
        GD.Print($"Bend on bank / in channel: {Mathf.RadToDeg(shallow.Heading.Angle()):F2} / {Mathf.RadToDeg(deep.Heading.Angle()):F2} degrees");
        if (!(shallow.WaveNumbers.Y > 1.4f * deep.WaveNumbers.Y && shallow.Heading.Y < -0.01f))
            throw new InvalidOperationException("A crest traversing the beach slope must shorten and turn shoreward.");
        float limit = 0.5f * FiniteDepthWave.BreakerHeightRatio * bed.Sample(Sandbar).X;
        if (!(shallow.Amplitude <= limit && deep.Amplitude > shallow.Amplitude))
            throw new InvalidOperationException("The shallow packet must lose excess energy relative to the incident wave.");
    }

    private static WaveParticlesRay ReleasePacket(CoastalBathymetry bed, Vector2 position)
    {
        using var random = new RandomNumberGenerator { Seed = 153 };
        var ray = new WaveParticlesRay();
        ray.Spawn(Vector2.Right, 0.6f, random, WaveParticlesRay.Birth.EstablishedSea, bed);
        ray.Center = position;
        ray.Heading = Vector2.Right;
        ray.Advance(WaveParticlesSolver.StepSeconds, bed);
        return ray;
    }

    private async Task CompareGpu(CoastalBathymetry bed)
    {
        var field = new SubViewport { Size = new Vector2I(ProfilePixels, 2), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(field);
        var probe = new ShaderMaterial { Shader = new Shader { Code = ShaderSource } };
        float start = -0.5f * ProfilePixels * ProbeStepM;
        probe.SetShaderParameter("profile_start", start);
        probe.SetShaderParameter("profile_step", ProbeStepM);
        probe.SetShaderParameter("profile_z", ProbeZ);
        probe.SetShaderParameter("coastal_bed", bed.Texture);
        field.AddChild(new ColorRect { Material = probe, Size = (Vector2)field.Size });
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = field.GetTexture().GetImage();
        CheckProfile(bed, image, start);
    }

    private static void CheckProfile(CoastalBathymetry bed, Image image, float start)
    {
        float error = 0;
        float weightError = 0;
        float fetchError = 0;
        for (int x = 0; x < ProfilePixels; x++)
        {
            var point = new Vector2(start + (x + 0.5f) * ProbeStepM, ProbeZ);
            float cpu = bed.Sample(point).X;
            float gpu = image.GetPixel(x, 0).R + CoastalBathymetry.MinDepthM;
            error = Mathf.Max(error, Mathf.Abs(gpu - cpu));
            weightError = Mathf.Max(weightError, Mathf.Abs(image.GetPixel(x, 0).G - CoastalBathymetry.ShoalingWeight(cpu)));
            fetchError = Mathf.Max(fetchError, Mathf.Abs(image.GetPixel(x, 0).B - bed.WindExposure(point, Vector2.Down)));
        }
        GD.Print($"GPU/CPU depth-profile maximum difference ({ProfilePixels} points): {error:F5} m");
        if (!(error < MaxGpuDepthErrorM && weightError < 0.003f && fetchError < 0.003f))
            throw new InvalidOperationException("The water material and wave packets must read the same soundings.");
    }
}
