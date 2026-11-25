using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class SwellShelterTest : AsyncSceneTest
{
    private const string BarrierGroup = "wave_barrier";
    private const float PierSpacingM = 24f;
    private const float FloodedRiseM = 60f;
    private const float SideProbeM = 7f;
    private const float RecoveryProbeM = 85f;
    private const float RequiredContrast = 0.18f;
    private const float OpenWaterGain = 0.9f;
    private static readonly Vector2 TestWharf = new(20, -126);
    private static readonly Vector2 FirstBreakwater = new(-112, -93);

    protected override Task RunTest()
    {
        CheckWharf(new CoastalBathymetry());
        CheckStation();
        Quit();
        return Task.CompletedTask;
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
        wharf.AddToGroup(BarrierGroup);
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

    private void CheckStation()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var sea = station.GetNode<Ocean>("Weather/Sea");
        var survey = new WaveBarrierGeometry(station, sea, sea.TerrainSurvey);
        var jetty = station.GetNode<Node3D>("Harbour/SupplyJetty");
        var footing = sea.ToLocal(jetty.ToGlobal(new Vector3(0, -2, 1.5f)));
        var footingXZ = new Vector2(footing.X, footing.Z);
        Require(survey.WaterlineAt(0).Any(edge => edge.A.DistanceTo(footingXZ) < 3f),
            "The playable supply jetty is missing from the blocking geometry.");
        CheckBreakwater(sea);
        station.Free();
    }

    private static void CheckBreakwater(Ocean sea)
    {
        const float swellOnlySpanM = 8f;
        var fft = sea.GetNode<FftSea>("FFTSea");
        var water = (ShaderMaterial)sea.MaterialOverride;
        var wind = water.GetShaderParameter("ocean_wind").AsVector2().Normalized();
        var advance = FftSeaSpectrum.OffshoreSwellHeading(wind) * SideProbeM;
        Vector2 Probe() => new(fft.SampleDisplacement(FirstBreakwater - advance, swellOnlySpanM).Length(),
            fft.SampleDisplacement(FirstBreakwater + advance, swellOnlySpanM).Length());
        sea.SetOffshoreRise(0);
        Vector2 emerged = Probe();
        sea.SetOffshoreRise(FloodedRiseM);
        Vector2 submerged = Probe();
        Require(submerged.X > 0 && submerged.Y > 0, "The open-sea probes must resolve an incident swell.");
        Vector2 gain = emerged / submerged;
        GD.Print($"First breakwater FFT displacement relative to the submerged pier: upwave {gain.X:F3}, downwave {gain.Y:F3}.");
        Require(gain.X > OpenWaterGain && gain.X - gain.Y > RequiredContrast,
            "The live station swell must respond to the emergent breakwater at a fixed spectral phase.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
