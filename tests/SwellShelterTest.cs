using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class SwellShelterTest : AsyncSceneTest
{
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
        CheckWharf(new CoastalBathymetry());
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
        var water = (ShaderMaterial)sea.MaterialOverride;
        var wind = water.GetShaderParameter("ocean_wind").AsVector2().Normalized();
        var advance = FftSeaSpectrum.OffshoreSwellHeading(wind) * SideProbeM;
        CheckBreakwater(sea, advance);
        if (RenderingServer.GetRenderingDevice() != null) await CheckGpuBreakwater(sea, advance);
        station.Free();
    }

    private static void CheckBreakwater(Ocean sea, Vector2 advance)
    {
        var fft = sea.GetNode<FftSea>("FFTSea");
        Vector2 Probe() => new(fft.SampleDisplacement(FirstBreakwater - advance, SwellOnlySpanM).Length(),
            fft.SampleDisplacement(FirstBreakwater + advance, SwellOnlySpanM).Length());
        sea.SetOffshoreRise(0);
        Vector2 emerged = Probe();
        sea.SetOffshoreRise(FloodedRiseM);
        Vector2 submerged = Probe();
        CheckPierGain(emerged, submerged, "CPU");
    }

    private static void CheckPierGain(Vector2 emerged, Vector2 submerged, string sampler)
    {
        Require(submerged.X > 0 && submerged.Y > 0, "The open-sea probes must resolve an incident swell.");
        var gain = emerged / submerged;
        GD.Print($"{sampler} breakwater displacement relative to the submerged pier: upwave {gain.X:F3}, downwave {gain.Y:F3}.");
        Require(gain.X > OpenWaterGain && gain.X - gain.Y > RequiredContrast,
            "The live station swell must respond to the emergent breakwater at a fixed spectral phase.");
    }

    private async Task CheckGpuBreakwater(Ocean sea, Vector2 advance)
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
        async Task<Vector2> ReadAt(float rise)
        {
            sea.SetOffshoreRise(rise);
            var water = (ShaderMaterial)sea.MaterialOverride;
            foreach (StringName parameter in OceanWaterline.MaterialInputs)
                probe.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = view.GetTexture().GetImage();
            return CheckOrbitProfile(sea, advance, transect, image);
        }
        var emerged = await ReadAt(0);
        var submerged = await ReadAt(FloodedRiseM);
        CheckPierGain(emerged, submerged, "GPU");
        view.Free();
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
