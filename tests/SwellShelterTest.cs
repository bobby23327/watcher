using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class SwellShelterTest : AsyncSceneTest
{
    private const float SurveyStepSeconds = 1f / 15f;
    private const int SurveyStepsPerFrame = 8;
    private const float TransmissionTolerance = 0.012f;
    private static readonly TimeSpan SurveyTimeout = TimeSpan.FromSeconds(30);
    private readonly List<double> _publicationMs = new();
    private readonly List<double> _ordinaryMs = new();
    private const float PierSpacingM = 24f;
    private const float FloodedRiseM = 60f;
    private const float SideProbeM = 7f;
    private const float RecoveryProbeM = 85f;
    private const float SwellOnlySpanM = 8f;
    private const int ProfileColumns = 9;
    private const float ProfileWidthM = 4.5f;
    private const float RequiredContrast = 0.18f;
    private const float OpenWaterGain = 0.9f;
    private static readonly TimeSpan MixerDrainInterval = TimeSpan.FromMilliseconds(160);
    private static readonly Vector2 TestWharf = new(20, -126);
    private static readonly Vector2 FirstBreakwater = new(-112, -93);
    private const string OrbitProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/ocean_surface.gdshaderinc"
        uniform vec2 probe_center;
        uniform vec2 probe_advance;
        uniform vec2 probe_transect;
        uniform float probe_grid_span;
        void fragment() {
            vec2 source = probe_center + probe_advance * (UV.y < 0.5 ? -1.0 : 1.0) + (UV.x - 0.5) * probe_transect;
            vec3 displacement;
            vec2 gradient;
            mat2 mapping;
            sample_swell_orbits_at(source, probe_grid_span, wave_clock, displacement, gradient, mapping);
            COLOR = vec4(displacement, 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        var bed = CoastTestSurvey.LoadFormer();
        CheckWharf(bed);
        await CheckOpening(bed);
        await CheckStation();
        // The island's surf and wind players release their samples on the audio thread.
        await Task.Delay(MixerDrainInterval);
        Quit();
    }

    private void CheckWharf(CoastalBathymetry bed)
    {
        var station = new Node3D { Position = new Vector3(27, 9, -32), Rotation = new Vector3(0, 0.64f, 0) };
        var ocean = new Node3D { Position = new Vector3(3, 1, 5), Rotation = new Vector3(0, -0.32f, 0) };
        station.AddChild(ocean);
        station.AddChild(BuildWharf(ocean.Transform));
        Root.AddChild(station);
        var geometry = new WaveBarrierGeometry(station, ocean, bed);
        var sections = geometry.WaterlineAt(0);
        Require(sections.Count > 0, "The transformed pier faces missed the waterline.");
        CheckWharfDirection(bed, sections, Vector2.Right);
        CheckWharfDirection(bed, sections, Vector2.Left);
        Require(geometry.WaterlineAt(FloodedRiseM).Count == 0, "A fully submerged model still intercepts surface waves.");
        geometry.Shutdown();
        station.Free();
    }

    private static Node3D BuildWharf(Transform3D oceanFrame)
    {
        var wharf = new Node3D();
        wharf.Transform = oceanFrame * new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2),
            new Vector3(TestWharf.X, 0, TestWharf.Y));
        wharf.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        var pierSize = new Vector3(12, 8, 4);
        foreach (float side in new[] { -1f, 1f })
            wharf.AddChild(MakeBox(Vector3.Right * side * PierSpacingM / 2, pierSize));
        wharf.AddChild(MakeBox(Vector3.Up * 5, new Vector3(PierSpacingM + pierSize.X, 2, pierSize.Z)));
        return wharf;
    }

    private static MeshInstance3D MakeBox(Vector3 center, Vector3 size) =>
        new() { Position = center, Mesh = new BoxMesh { Size = size } };

    private static void CheckWharfDirection(CoastalBathymetry bed, IReadOnlyList<(Vector2 A, Vector2 B)> edges,
        Vector2 heading)
    {
        var field = new SwellShelterField(bed, heading);
        field.Rebuild(edges);
        var pier = TestWharf + Vector2.Down * (PierSpacingM / 2);
        float incoming = field.TransmissionAt(pier - heading * SideProbeM);
        float lee = field.TransmissionAt(pier + heading * SideProbeM);
        float gap = field.TransmissionAt(TestWharf + heading * SideProbeM);
        float recovered = field.TransmissionAt(pier + heading * RecoveryProbeM);
        GD.Print($"Wharf transmission for {heading}: upwave {incoming:F3}, downwave {lee:F3}, passage {gap:F3}, far {recovered:F3}.");
        Require(incoming > OpenWaterGain && incoming - lee > RequiredContrast, "An emerging pier must shelter only its downwave side.");
        Require(gap - lee > RequiredContrast, "The passage beneath the raised beam should transmit the swell.");
        Require(recovered - lee > RequiredContrast, "The finite-width pier shadow did not recover offshore.");
        field.Rebuild(Array.Empty<(Vector2, Vector2)>());
        Require(field.TransmissionAt(pier + heading * SideProbeM) > OpenWaterGain, "Removing a barrier left its wave shadow behind.");
        field.Shutdown();
    }

    private async Task CheckOpening(CoastalBathymetry bed)
    {
        var center = new Vector2(0, -190);
        const float HalfWidthMeters = 30;
        var field = new SwellShelterField(bed, Vector2.Right);
        try
        {
            var thirty = await MeasureBreach(field, center, HalfWidthMeters, 30);
            var oneTwenty = await MeasureBreach(field, center, HalfWidthMeters, 120);
            const float ArrivalToleranceSeconds = 0.25f;
            Require(thirty.Zip(oneTwenty, (a, b) => Mathf.Abs(a - b)).All(d => d < ArrivalToleranceSeconds),
                "The breach must propagate at the same speed at 30 and 120 FPS.");
            await CheckTurn(field, center, HalfWidthMeters);
        }
        finally { field.Shutdown(); }
    }

    private static async Task<float[]> MeasureBreach(SwellShelterField field, Vector2 center, float halfWidth, int fps)
    {
        float[] distances = [5, 20, 40];
        var probes = distances.Select(d => center + Vector2.Right * d).ToArray();
        field.Initialize([(center + Vector2.Up * halfWidth, center + Vector2.Down * halfWidth)], Vector2.Right, 0);
        var initial = probes.Select(field.TransmissionAt).ToArray();
        Require(initial.All(gain => gain < OpenWaterGain), "The wall must shelter every probe before the breach.");
        field.SetForcing(Array.Empty<(Vector2, Vector2)>(), Vector2.Right, 0);
        var arrivals = new float[probes.Length];
        const int MaxSimulationSeconds = 15;
        for (int tick = 1; tick <= fps * MaxSimulationSeconds; tick++)
        {
            field.Advance(1f / fps, FftSea.PeakLengthM.X);
            for (int i = 0; i < probes.Length; i++)
                if (arrivals[i] == 0 && field.TransmissionAt(probes[i]) >= (initial[i] + 1) / 2)
                    arrivals[i] = (float)tick / fps;
            if (arrivals[^1] > 0) break;
            // A paced clock gives the background solver time to finish each forecast on a headless runner.
            await Task.Delay(TimeSpan.FromSeconds(1.0 / fps));
        }
        Require(arrivals[0] > 0 && arrivals[0] < arrivals[1] && arrivals[1] < arrivals[2],
            "The 5/20/40 m probes must recover in distance order.");
        GD.Print($"Breach half-recovery at {fps} FPS, 5/20/40 m: {string.Join("/", arrivals.Select(t => t.ToString("F2")))} s.");
        return arrivals;
    }

    private async Task CheckTurn(SwellShelterField field, Vector2 center, float halfWidth)
    {
        field.SetForcing([(center + Vector2.Up * halfWidth, center + Vector2.Down * halfWidth)], Vector2.Left, 0);
        float West() => field.TransmissionAt(center + Vector2.Left * SideProbeM);
        float East() => field.TransmissionAt(center + Vector2.Right * SideProbeM);
        await AdvanceUntil(() => West() < OpenWaterGain - RequiredContrast && East() > OpenWaterGain,
            () => field.Advance(SurveyStepSeconds, FftSea.PeakLengthM.X), "Turning the swell did not move the lee to the west.");
    }

    private async Task CheckStation()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        station.ProcessMode = Node.ProcessModeEnum.Disabled;
        var sea = station.GetNode<Ocean>("Weather/Sea");
        var survey = new WaveBarrierGeometry(station, sea, sea.TerrainSurvey);
        var jetty = station.GetNode<Node3D>("Harbour/SupplyJetty");
        var footing = sea.ToLocal(jetty.ToGlobal(new Vector3(0, -2, 1.5f)));
        var footingXZ = new Vector2(footing.X, footing.Z);
        Require(survey.WaterlineAt(0).Any(edge => edge.A.DistanceTo(footingXZ) < 3f),
            "The playable supply jetty is missing from the blocking geometry.");
        var wind = ((ShaderMaterial)sea.MaterialOverride).GetShaderParameter("ocean_wind").AsVector2().Normalized();
        var advance = FftSeaSpectrum.OffshoreSwellHeading(wind, 0) * SideProbeM;
        var reference = MakeReference(sea, survey, advance);
        survey.Shutdown();
        await CheckBreakwater(sea, advance, reference);
        if (RenderingServer.GetRenderingDevice() != null) await CheckGpuBreakwater(sea, advance, reference);
        await CheckDynamicModels(station, sea, advance, reference);
        PrintShelterTiming("upload", _publicationMs);
        PrintShelterTiming("no-upload", _ordinaryMs);
        station.Free();
    }

    private static Vector2 MakeReference(Ocean sea, WaveBarrierGeometry survey, Vector2 advance)
    {
        var heading = advance.Normalized();
        var field = new SwellShelterField(sea.TerrainSurvey, heading);
        float Sample(float rise)
        {
            field.Initialize(survey.WaterlineAt(rise), heading, rise);
            return field.TransmissionAt(FirstBreakwater + advance);
        }
        try { return new Vector2(Sample(0), Sample(FloodedRiseM)); }
        finally { field.Shutdown(); }
    }

    private async Task AdvanceUntil(Func<bool> reached, Action step, string failure)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (!reached())
        {
            if (deadline.Elapsed > SurveyTimeout) throw new TimeoutException(failure);
            for (int i = 0; i < SurveyStepsPerFrame && !reached(); i++) step();
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        }
    }

    private void AdvanceShelter(Ocean sea, float waveDelta)
    {
        long prior = sea.ShelterPublicationCount;
        ulong start = Time.GetTicksUsec();
        sea.AdvanceWaveShelter(SurveyStepSeconds, waveDelta);
        var elapsed = Time.GetTicksUsec() - start;
        var durations = sea.ShelterPublicationCount != prior ? _publicationMs : _ordinaryMs;
        durations.Add(elapsed / 1000.0);
    }

    private static void PrintShelterTiming(string condition, List<double> durations)
    {
        Require(durations.Count > 0, $"The shelter test never sampled a {condition} tick.");
        GD.Print($"Shelter main thread {condition} n={durations.Count}, P50/P95/max ms={SwellShelterPerformance.Percentiles(durations)}");
    }

    private Task ReachTransmission(Ocean sea, Vector2 probe, float expected)
    {
        return AdvanceUntil(() => Mathf.Abs(sea.SwellTransmissionAt(probe) - expected) <= TransmissionTolerance,
            () => AdvanceShelter(sea, SurveyStepSeconds),
            $"Transmission at {probe} did not approach {expected:F3}.");
    }

    private async Task CheckBreakwater(Ocean sea, Vector2 advance, Vector2 reference)
    {
        var fft = sea.GetNode<FftSea>("FFTSea");
        Vector2 Probe() => new(fft.SampleDisplacement(FirstBreakwater - advance, SwellOnlySpanM).Length(),
            fft.SampleDisplacement(FirstBreakwater + advance, SwellOnlySpanM).Length());
        sea.SetOffshoreRise(0);
        await ReachTransmission(sea, FirstBreakwater + advance, reference.X);
        Vector2 emerged = Probe();
        float before = sea.SwellTransmissionAt(FirstBreakwater + advance);
        sea.SetOffshoreRise(FloodedRiseM);
        for (int i = 0; i < SurveyStepsPerFrame; i++) AdvanceShelter(sea, 0);
        Require(sea.SwellTransmissionAt(FirstBreakwater + advance) == before, "A paused clock advanced the wave shadow.");
        await ReachTransmission(sea, FirstBreakwater + advance, reference.Y);
        Vector2 submerged = Probe();
        CheckPierGain(emerged, submerged, "CPU");
    }

    private async Task CheckDynamicModels(WatchStation station, Ocean sea, Vector2 advance, Vector2 reference)
    {
        var pillars = station.GetNode<MeshInstance3D>("Weather/Horizon/AbandonedBreakwaters");
        var lee = FirstBreakwater + advance;
        sea.SetOffshoreRise(0);
        await ReachTransmission(sea, lee, reference.X);
        pillars.Hide();
        await ReachTransmission(sea, lee, reference.Y);
        pillars.Show();
        await ReachTransmission(sea, lee, reference.X);
        sea.SetAirVelocity(Vector2.Left * AirConditions.FairSpeed);
        for (int i = 0; i < SurveyStepsPerFrame; i++) AdvanceShelter(sea, SurveyStepSeconds);
        Require(Mathf.Abs(sea.SwellTransmissionAt(lee) - reference.X) < TransmissionTolerance * 2,
            "The wave shadow moved before the FFT advanced its swell heading.");
        var original = pillars.Position;
        pillars.Position += Vector3.Back * PierSpacingM;
        await ReachTransmission(sea, lee, reference.Y);
        pillars.Position = original;
        await ReachTransmission(sea, lee, reference.X);
        pillars.RemoveFromGroup(WaveBarrierGeometry.BarrierGroup);
        await ReachTransmission(sea, lee, reference.Y);
        pillars.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        await ReachTransmission(sea, lee, reference.X);
        await CheckTreeMembership(sea, pillars, lee, reference);
        await CheckTideDrag(sea, lee, reference.Y);
    }

    private async Task CheckTreeMembership(Ocean sea, MeshInstance3D pillars, Vector2 lee, Vector2 reference)
    {
        var parent = pillars.GetParent();
        parent.RemoveChild(pillars);
        await ReachTransmission(sea, lee, reference.Y);
        parent.AddChild(pillars);
        await ReachTransmission(sea, lee, reference.X);
    }

    private async Task CheckTideDrag(Ocean sea, Vector2 lee, float expected)
    {
        for (int rise = 1; rise <= FloodedRiseM; rise++)
        {
            sea.SetOffshoreRise(rise);
            AdvanceShelter(sea, SurveyStepSeconds);
        }
        await ReachTransmission(sea, lee, expected);
    }

    private static void CheckPierGain(Vector2 emerged, Vector2 submerged, string sampler)
    {
        Require(submerged.X > 0 && submerged.Y > 0, "The open-sea probes must resolve an incident swell.");
        var gain = emerged / submerged;
        GD.Print($"{sampler} breakwater displacement relative to the submerged pier: upwave {gain.X:F3}, downwave {gain.Y:F3}.");
        Require(gain.X > OpenWaterGain && gain.X - gain.Y > RequiredContrast,
            "The live station swell must respond to the emergent breakwater at a fixed spectral phase.");
    }

    private async Task CheckGpuBreakwater(Ocean sea, Vector2 advance, Vector2 reference)
    {
        var probe = new ShaderMaterial { Shader = new Shader { Code = OrbitProbe } };
        var view = new SubViewport { Size = new Vector2I(ProfileColumns, 2), UseHdr2D = true, Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        view.AddChild(new ColorRect { Size = (Vector2)view.Size, Material = probe });
        Root.AddChild(view);
        var transect = advance.Orthogonal().Normalized() * ProfileWidthM;
        probe.SetShaderParameter("probe_center", FirstBreakwater);
        probe.SetShaderParameter("probe_advance", advance);
        probe.SetShaderParameter("probe_transect", transect);
        probe.SetShaderParameter("probe_grid_span", SwellOnlySpanM);
        Task<Vector2> ReadCurrent() => ReadProfile(sea, advance, transect, probe, view);
        var lee = FirstBreakwater + advance;
        sea.SetOffshoreRise(0);
        await ReachTransmission(sea, lee, reference.X);
        var emerged = await ReadCurrent();
        sea.SetOffshoreRise(FloodedRiseM);
        await AdvanceUntil(() => sea.SwellTransmissionAt(lee) > reference.X + TransmissionTolerance * 2,
            () => AdvanceShelter(sea, SurveyStepSeconds), "GPU transition did not begin.");
        Require(sea.SwellTransmissionAt(lee) < reference.Y - TransmissionTolerance, "The visible wave shadow snapped to its final state.");
        await ReadCurrent();
        await ReachTransmission(sea, lee, reference.Y);
        var submerged = await ReadCurrent();
        CheckPierGain(emerged, submerged, "GPU");
        view.Free();
    }

    private async Task<Vector2> ReadProfile(Ocean sea, Vector2 advance, Vector2 transect, ShaderMaterial probe, SubViewport view)
    {
        var water = (ShaderMaterial)sea.MaterialOverride;
        foreach (StringName parameter in OceanWaterline.MaterialInputs)
            probe.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        return CheckOrbitProfile(sea, advance, transect, image);
    }

    private static Vector2 CheckOrbitProfile(Ocean sea, Vector2 advance, Vector2 transect, Image image)
    {
        var water = (ShaderMaterial)sea.MaterialOverride;
        float chop = (float)water.GetShaderParameter("orbital_steepness");
        var axes = new Vector3(chop, 1f, chop);
        var fft = sea.GetNode<FftSea>("FFTSea");
        var centerOrbits = Vector2.Zero;
        float maxError = 0;
        for (int row = 0; row < image.GetHeight(); row++)
        for (int column = 0; column < ProfileColumns; column++)
        {
            float across = (column + 0.5f) / ProfileColumns - 0.5f;
            var source = FirstBreakwater + (row == 0 ? -advance : advance) + across * transect;
            var expected = fft.SampleDisplacement(source, SwellOnlySpanM) * axes;
            var color = image.GetPixel(column, row);
            var gpu = new Vector3(color.R, color.G, color.B);
            maxError = Mathf.Max(maxError, expected.DistanceTo(gpu));
            if (column == ProfileColumns / 2) centerOrbits[row] = gpu.Length();
        }
        GD.Print($"Breakwater CPU/GPU displacement error at {sea.OffshoreRiseMeters:F0} m rise: {maxError:F5} m.");
        Require(maxError <= OceanWaterline.ToleranceMeters, "Rendered breakwater orbit disagrees with the physics sampler.");
        return centerOrbits;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
