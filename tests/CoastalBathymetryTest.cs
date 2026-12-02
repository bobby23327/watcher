using Godot;
using System;
using System.Linq;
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
        var bed = CoastTestSurvey.LoadSouthBay();
        CheckSurvey(bed);
        var watchSurvey = CoastTestSurvey.Definition;
        var watch = new CoastalBathymetry(watchSurvey);
        CheckWindowCoast(watch);
        CheckOffsetSurvey();
        CheckWavePath(bed);
        CheckRaisedWave(bed);
        CheckFloodedBank(bed);
        CheckWetMask(bed);
        CheckShoreBreakerTravel(bed);
        CheckFetch(bed);
        if (RenderingServer.GetRenderingDevice() != null)
        {
            CheckOffshoreElevationTexture(watchSurvey, watch);
            await CompareGpu(bed);
        }
        GD.Print("Surveyed coastal bathymetry and finite-depth packets passed.");
        Quit();
    }

    private static void CheckOffshoreElevationTexture(CoastSurveyDefinition survey, CoastalBathymetry bed)
    {
        using var rendered = bed.Texture.GetImage();
        var source = survey.Soundings;
        var size = source.GetSize();
        if (rendered.GetSize() != size || rendered.GetFormat() != source.GetFormat() || rendered.HasMipmaps()
            || survey.OffshoreElevationBlendMeters <= 0f)
            throw new InvalidOperationException("WATCH offshore shading requires the existing sounding texture layout and an elevation blend.");

        for (int z = 0; z < size.Y; z++)
        for (int x = 0; x < size.X; x++)
        {
            var margins = new Vector2I(x, z).Min(size - new Vector2I(x, z) - Vector2I.One);
            float distance = Mathf.Min(margins.X, margins.Y) * bed.CellMeters;
            var raw = source.GetPixel(x, z);
            var point = bed.Bounds.Position + (new Vector2(x, z) + Vector2.One * 0.5f) * bed.CellMeters;
            if (bed.ShoreProfile(point, 0f).Depth != -raw.A)
                throw new InvalidOperationException($"The rendered blend changed raw elevation at {point}.");
            if (distance < survey.OffshoreElevationBlendMeters)
            {
                float weight = Mathf.SmoothStep(0f, survey.OffshoreElevationBlendMeters, distance);
                raw.A = (float)(Half)Mathf.Lerp(-CoastalBathymetry.OffshoreDepthM, raw.A, weight);
            }
            if (rendered.GetPixel(x, z) != raw)
                throw new InvalidOperationException($"WATCH sounding texture has an invalid offshore elevation blend at {point}.");
        }
        GD.Print("WATCH rendered elevation joins the offshore fallback on all four edges while CPU soundings and RGB channels retain the survey.");
    }

    private static void CheckWindowCoast(CoastalBathymetry bed)
    {
        var berth = bed.Sample(new(-42, 55.2f));
        var strait = bed.Sample(new(-37, -44));
        var cave = bed.ShoreProfile(new(42, -114), 0);
        var refuge = bed.ShoreProfile(new(27, -109), 0);
        var beach = bed.ShoreProfile(new(-63.5f, 46.5f), 0);
        if (berth.X < 5 || strait.X < 8 || cave.Depth is < 0.65f or > 1.1f || refuge.Depth > -0.7f ||
            beach.Depth > -1.3f || beach.Rock > 0.01f)
            throw new InvalidOperationException("The window chart lost its berth, fairway, tide cave or dry sand landing.");
    }

    private static void CheckOffsetSurvey()
    {
        using var image = Image.CreateEmpty(3, 2, false, Image.Format.Rgbah);
        using var shore = Image.CreateEmpty(3, 2, false, Image.Format.Rh);
        image.SetPixel(2, 1, new Color(1, 0.75f, 0, 0));
        using var grid = new CoastSurveyGrid { Size = new(3, 2), CenterMeters = new(30, -20), CellMeters = 2 };
        using var profile = new CoastSurveyDefinition { Soundings = image, ShoreDistance = shore, Grid = grid };
        var bed = new CoastalBathymetry(profile);
        var sample = bed.Sample(new(32, -19));
        if (sample != new Vector2(CoastalBathymetry.OffshoreDepthM, 0.75f) || bed.Bounds.Size != new Vector2(6, 4))
            throw new InvalidOperationException("The rectangular sounding raster ignored its local origin or cell size.");
        var uv = new Vector2(32 * bed.GridMapping.X + bed.GridMapping.Z, -19 * bed.GridMapping.Y + bed.GridMapping.W);
        if (!uv.IsEqualApprox(new(2.5f / 3, 1.5f / 2))) throw new InvalidOperationException("GPU mapping missed the surveyed cell center.");
    }

    private static void CheckShoreBreakerTravel(CoastalBathymetry bed)
    {
        const int sampleHz = 24;
        int sampleCount = Mathf.CeilToInt(sampleHz * 2 * ShoreBreakerTrain.GroupPeriodS);
        var shoreward = new Vector2(-9, 37);
        var seaward = shoreward + Vector2.Down * WaveParticlesField.CellMeters;
        var alongshore = new Vector2(-1, 33);
        using var field = new WaveParticlesField();
        var emptySea = new Godot.Collections.Array<WaveParticlesRay>();
        field.SurveyBreakers(bed, RaisedSeaM, WaveBarrierSegments.Empty);
        var inner = new float[sampleCount];
        var outer = new float[sampleCount];
        var side = new float[sampleCount];
        var approach = new ShoreApproachTrace(sampleCount);
        for (int i = 0; i < sampleCount; i++)
        {
            field.Rasterize(emptySea);
            field.AddShoreBreakers(i / (double)sampleHz, 0, 1);
            field.PublishSnapshot();
            inner[i] = WaveParticles.FairGain * field.HeightAt(shoreward, 1);
            outer[i] = WaveParticles.FairGain * field.HeightAt(seaward, 1);
            side[i] = WaveParticles.FairGain * field.HeightAt(alongshore, 1);
            approach.Sample(field, i);
            if (field.HeightAt(CliffCap, 1) != 0 || field.HeightAt(Channel, 1) != 0)
                throw new InvalidOperationException("Beach breakers reached the cliff or deep channel.");
        }
        CheckTravelAndRelief(outer, inner, sampleHz);
        CheckArrivalIntervals(outer, sampleHz);
        CheckSeparateArrivals(outer, side, seaward, alongshore, sampleHz);
        CheckIncomingSwell(approach.Far, approach.Middle, outer, sampleHz);
        approach.CheckMovingPeaks(sampleHz);
        CheckBlockedBreaker(field, bed, seaward, emptySea);
    }

    private static void CheckIncomingSwell(float[] far, float[] middle, float[] inner, int hz)
    {
        float relief = far.Max() - far.Min();
        var offshore = PropagationLag(far, middle, hz);
        var inshore = PropagationLag(middle, inner, hz);
        GD.Print($"Sand approach at 30 / 16 / 4 m from shore: outer relief {relief:F2} m, " +
            $"lags {offshore.Delay:F2} / {inshore.Delay:F2} s, correlations {offshore.Fit:F2} / {inshore.Fit:F2}.");
        if (relief < 0.35f || Math.Min(offshore.Delay, inshore.Delay) < 1.0f || Math.Min(offshore.Fit, inshore.Fit) < 0.7f)
            throw new InvalidOperationException("The outside shoulder must rise first and travel through both nearer gauges.");
    }

    private static (float Delay, float Fit) PropagationLag(float[] outside, float[] inside, int hz)
    {
        int limit = hz * 5;
        double best = double.NegativeInfinity;
        int bestLag = 0;
        for (int lag = -limit; lag <= limit; lag++)
        {
            double sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
            int count = outside.Length - 2 * limit;
            for (int i = limit; i < outside.Length - limit; i++)
            {
                double x = outside[i], y = inside[i + lag];
                sx += x; sy += y; xx += x * x; yy += y * y; xy += x * y;
            }
            double power = (xx - sx * sx / count) * (yy - sy * sy / count);
            if (power <= 0) continue;
            double fit = (xy - sx * sy / count) / Math.Sqrt(power);
            if (fit > best) (best, bestLag) = (fit, lag);
        }
        return (bestLag / (float)hz, (float)best);
    }

    private static void CheckTravelAndRelief(float[] outer, float[] inner, int sampleHz)
    {
        const float minimumFairBreakerRangeM = 0.95f;
        int arrival = RisingCrossing(outer, 1);
        float delay = (RisingCrossing(inner, arrival) - arrival) / (float)sampleHz;
        var limits = new Vector2(outer.Min(), outer.Max());
        GD.Print($"Beach breaker crossed 2 m shoreward in {delay:F2} s; seaward trough/crest {limits.X:F2}/{limits.Y:F2} m.");
        if (delay < 0.20f || delay > 1.5f || limits.Y - limits.X < minimumFairBreakerRangeM)
            throw new InvalidOperationException("The fair-weather breaker lost its trough-to-crest relief or its shoreward propagation.");
    }

    private static void CheckSeparateArrivals(float[] a, float[] b, Vector2 first, Vector2 second, int hz)
    {
        const float raisedM = 0.18f, quietM = 0.02f;
        int firstOnly = 0, secondOnly = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] >= raisedM && b[i] <= quietM) firstOnly++;
            if (b[i] >= raisedM && a[i] <= quietM) secondOnly++;
        }
        GD.Print($"Beach gauges {first} / {second}, independently raised: {firstOnly / (float)hz:F2} / {secondOnly / (float)hz:F2} s.");
        if (Math.Min(firstOnly, secondOnly) < hz / 2)
            throw new InvalidOperationException("The two sand reaches have started breaking in lockstep.");
    }

    private static void CheckArrivalIntervals(float[] heights, int sampleHz)
    {
        int previous = -1, shortest = int.MaxValue, longest = 0, count = 0;
        for (int i = 1; i < heights.Length; i++)
        {
            if (heights[i - 1] > 0 || heights[i] <= 0) continue;
            if (previous >= 0)
            {
                shortest = Math.Min(shortest, i - previous);
                longest = Math.Max(longest, i - previous);
                count++;
            }
            previous = i;
        }
        GD.Print($"Fair beach: {count} successive arrival intervals, {shortest / (float)sampleHz:F2}–{longest / (float)sampleHz:F2} s.");
        if (count < 4 || longest - shortest < sampleHz)
            throw new InvalidOperationException("Successive surveyed waves have lost their arrival-time variation.");
    }

    private static void CheckBlockedBreaker(WaveParticlesField field, CoastalBathymetry bed, Vector2 point,
        Godot.Collections.Array<WaveParticlesRay> emptySea)
    {
        field.Rasterize(emptySea);
        field.AddShoreBreakers(1, -bed.ShoreProfile(point, RaisedSeaM).Depth - 1, 1);
        field.PublishSnapshot();
        if (field.HeightAt(point, 1) != 0) throw new InvalidOperationException("A drained beach cell still carried a breaker.");
        var wall = new WaveBarrierSegments([(new(-100, 41), new(100, 41))]);
        field.SurveyBreakers(bed, RaisedSeaM, wall);
        field.Rasterize(emptySea);
        field.AddShoreBreakers(1, 0, 1);
        field.PublishSnapshot();
        if (field.HeightAt(point, 1) != 0) throw new InvalidOperationException("A closed approach admitted a shore breaker.");
        if (field.HeightAt(new(-9, 65), 1) != 0)
            throw new InvalidOperationException("An offshore packet claimed a receiving beach across a closed breakwater.");
    }

    private static int RisingCrossing(float[] heights, int start)
    {
        for (int i = start; i < heights.Length; i++)
            if (heights[i - 1] <= 0 && heights[i] > 0) return i;
        throw new InvalidOperationException("The beach did not receive a travelling wave.");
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
        var ocean = bed.Sample(Vector2.One * (bed.Bounds.End.X + 10));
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
        float deepK = ReleasePacket(bed, Vector2.Right * bed.Bounds.End.X).WaveNumbers.Y;
        float WaterDepth(Vector2 point) => bed.Sample(point).X + bed.OffshoreRiseAt(point, RaisedSeaM);
        float depth = WaterDepth(Sandbar);
        var expected = FiniteDepthWave.Resolve(deepK, depth);
        var step = Vector2.Down * bed.CellMeters;
        float gradientZ = (WaterDepth(Sandbar + step) - WaterDepth(Sandbar - step)) / (2 * bed.CellMeters);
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
        solver.Start(Vector2.Right, bed);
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
        probe.SetShaderParameter("coastal_grid", bed.GridMapping);
        probe.SetShaderParameter("stone_terrain", bed.Texture);
        probe.SetShaderParameter("stone_cell_m", bed.CellMeters);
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
