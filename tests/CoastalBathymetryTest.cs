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
    private const float RaisedSeaM = 18f;
    private const string ShaderSource = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/wave_particles.gdshaderinc"
        #include "res://world/island/materials/stone_reflection.gdshaderinc"
        uniform float profile_start;
        uniform float profile_step;
        uniform float profile_z;
        void fragment() {
            if (FRAGCOORD.y < 1.0) {
                vec2 point = vec2(profile_start + FRAGCOORD.x * profile_step, profile_z);
                float depth = coastal_bed_depth_m(point);
                COLOR = vec4(depth - BED_DEPTH_RANGE_M.x, seabed_shoaling_weight(depth), local_wind_exposure(point, vec2(0, 1)), 1.0);
            } else {
                vec3 stair = vec3(-40.1, 16.5, 32.0);
                vec3 uphill = normalize(vec3(-1, 0.12, 0));
                vec3 downhill = normalize(vec3(1, 0.12, 0));
                COLOR = vec4(stone_sky_occlusion(stair, uphill, 0.25).a,
                    stone_sky_occlusion(stair, downhill, 0.25).a,
                    stone_sky_occlusion(stair + vec3(0, 12, 0), uphill, 0.25).a, 1.0);
            }
        }
        """;

    protected override async Task RunTest()
    {
        var bed = new CoastalBathymetry();
        CheckSurvey(bed);
        CheckWavePath(bed);
        CheckRaisedWave(bed);
        CheckFloodedBank(bed);
        CheckWetMask(bed);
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

    private static void CheckRaisedWave(CoastalBathymetry bed)
    {
        var flat = ReleasePacket(bed, Sandbar);
        var raised = ReleasePacket(bed, Sandbar, RaisedSeaM);
        float deepK = ReleasePacket(bed, Vector2.Right * CoastalBathymetry.HalfExtentM).WaveNumbers.Y;
        float WaterDepth(Vector2 point) => bed.Sample(point).X + bed.OffshoreRiseAt(point, RaisedSeaM);
        float depth = WaterDepth(Sandbar);
        var expected = FiniteDepthWave.Resolve(deepK, depth);
        var step = Vector2.Down * CoastalBathymetry.CellM;
        float gradientZ = (WaterDepth(Sandbar + step) - WaterDepth(Sandbar - step)) / (2 * CoastalBathymetry.CellM);
        float expectedTurn = -expected.RefractionRate * gradientZ * WaveParticlesSolver.StepSeconds;
        float speed = Sandbar.DistanceTo(raised.Center) / WaveParticlesSolver.StepSeconds;
        GD.Print($"Raised sandbar: depth {depth:F3} m, wavelength {Mathf.Tau / raised.WaveNumbers.Y:F3} m, " +
            $"group speed {speed:F3} m/s, bend {Mathf.RadToDeg(raised.Heading.Angle()):F3}°, amplitude {raised.Amplitude:F3} m.");
        if (Mathf.Abs(speed - expected.GroupSpeed) > 0.0001f || Mathf.Abs(raised.WaveNumbers.Y - expected.WaveNumber) > 0.0001f
            || Mathf.Abs(raised.Heading.Angle() - expectedTurn) > 0.0001f || raised.Amplitude <= flat.Amplitude
            || raised.Amplitude > 0.5f * FiniteDepthWave.BreakerHeightRatio * depth + 0.0001f)
            throw new InvalidOperationException("Raised packets must refract, disperse and break at the effective water depth.");
    }

    private static void CheckFloodedBank(CoastalBathymetry bed)
    {
        // This emission site is just below the packet draft on the flat survey.
        const ulong shallowBankSeed = 25277;
        using var random = new RandomNumberGenerator { Seed = shallowBankSeed };
        var flat = new WaveParticlesRay();
        flat.Spawn(Vector2.Right, 0, random, WaveParticlesRay.Birth.EstablishedSea, bed);
        random.Seed = shallowBankSeed;
        var raised = new WaveParticlesRay();
        raised.Spawn(Vector2.Right, 0, random, WaveParticlesRay.Birth.EstablishedSea, bed, offshoreRiseMeters: RaisedSeaM);
        var bank = raised.Center;
        if (!flat.Center.IsEqualApprox(-bank) || bed.Sample(bank).X >= FiniteDepthWave.MinNavigableDepthM
            || bed.SampleWaterColumn(bank, RaisedSeaM).X <= FiniteDepthWave.MinNavigableDepthM)
            throw new InvalidOperationException("The newly navigable sandbank should admit a wave birth.");
        raised.Advance(0.001f, bed, RaisedSeaM);
        if (raised.Age >= raised.Lifetime || raised.Center == bank)
            throw new InvalidOperationException("The packet grounded while there was still water to travel through.");
        raised.Advance(0.001f, bed, 0);
        if (raised.Age < raised.Lifetime || raised.Amplitude != 0)
            throw new InvalidOperationException("The packet on exposed sand must run out after lowering the water.");
    }

    private static void CheckWetMask(CoastalBathymetry bed)
    {
        var point = new Vector2(-9, 37);
        var ray = new WaveParticlesRay { Center = point, AlongRadius = 5, CrestRadius = 5, Lifetime = 1, Amplitude = 1 };
        var rays = new Godot.Collections.Array<WaveParticlesRay> { ray };
        var solver = new WaveParticlesSolver();
        solver.Start(Vector2.Right);
        var field = solver.Field;
        foreach (float rise in new[] { 0f, RaisedSeaM, 0f })
        {
            solver.PrepareSteps(Vector2.Zero, WaveParticlesSolver.Population.Continue, Vector2.Right, 1, 1, rise);
            field.Rasterize(rays);
            field.PublishSnapshot();
            float crest = WaveParticlesRay.SpectralWeights.Dot(Vector3.One);
            float depth = bed.Sample(point).X + bed.OffshoreRiseAt(point, rise);
            float expected = crest * Mathf.SmoothStep(0, WaveParticlesField.FullPacketDepthM, depth);
            if (Mathf.Abs(field.HeightAt(point, 1) - expected) > 0.0001f)
                throw new InvalidOperationException("The wave atlas must reconstruct the crest with the current water column.");
        }
    }

    private static WaveParticlesRay ReleasePacket(CoastalBathymetry bed, Vector2 position, float offshoreRiseMeters = 0)
    {
        using var random = new RandomNumberGenerator { Seed = 153 };
        var ray = new WaveParticlesRay();
        ray.Spawn(Vector2.Right, 0.6f, random, WaveParticlesRay.Birth.EstablishedSea, bed);
        ray.Center = position;
        ray.Heading = Vector2.Right;
        ray.Advance(WaveParticlesSolver.StepSeconds, bed, offshoreRiseMeters);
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
        probe.SetShaderParameter("stone_terrain", bed.Texture);
        probe.SetShaderParameter("stone_cell_m", CoastalBathymetry.CellM);
        probe.SetShaderParameter("stone_coast_from_world", Transform3D.Identity);
        field.AddChild(new ColorRect { Material = probe, Size = (Vector2)field.Size });
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = field.GetTexture().GetImage();
        CheckProfile(bed, image, start);
        var rock = image.GetPixel(0, 1);
        GD.Print($"Lookout stair sky obstruction toward rock / open sea / above crest: {rock.R:F3}, {rock.G:F3}, {rock.B:F3}.");
        if (rock.R < 0.95f || rock.G > 0.02f || rock.B > 0.02f)
            throw new InvalidOperationException("Only the reflection ray entering the lookout's rock wall should lose the sky.");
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
