using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static VoyageStructureImpact;

public partial class VoyageStructureImpactTest : AsyncSceneTest
{
    private const float ProbeTide = 0.65f;
    private const float ProbeTime = 24f;
    private const float WaveStep = 0.105f;
    private const int CalmSteps = 15;
    private const int StormSteps = 170;
    private const int SamplesPerPillar = 36;
    private const float PillarRadius = 10f;
    private static readonly Rect2 Footprint = new(-34f, -11f, 68f, 22f);
    private static readonly VoyageObstacle Fortress = new("impact_fixture", VoyageObstacleKind.Fortress, 0, new(1780f, -2460f), 0f, 0);
    private static readonly AirConditions StormAir = new(0f, 19f, 36f);
    private Ocean _sea;
    private Camera3D _camera;
    private Node3D _visual;
    private VoyageStructureImpact _impact;
    private readonly IWaterlineSection _section = new PillarSection();

    private sealed class PillarSection : IWaterlineSection
    {
        public Rect2 Bounds => Footprint;
        public float SignedAt(Vector2 point, float elevation) => Pillars(point, elevation);
        public void CollectContacts(float elevation, List<WaterlineContact> contacts)
        {
            contacts.Clear();
            contacts.AddRange(BuildContour());
        }
    }

    protected override async Task RunTest()
    {
        CheckContour();
        CheckBakedMaterials();
        Initialize();
        var contour = BuildContour();
        _sea.SetSeaState(Vector2.Down);
        _sea.RestoreVoyageWaveTime(ProbeTime);
        for (int i = 0; i < CalmSteps; i++) Step(contour, default);
        Require(_impact.GetNodeOrNull<MultiMeshInstance3D>("Spray") == null, "Calm water emitted an impact.");
        var burst = MeasureStorm(contour);
        Require(burst.Multimesh.VisibleInstanceCount is > 0 and <= 7, "Storm spray exceeded its live burst budget.");
        if (RenderingServer.GetRenderingDevice() != null)
        {
            for (int i = 0; i < 3; i++) Step(contour, StormAir);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        CheckRebase(burst, contour);
        _impact.Clear();
        Require(burst.Multimesh.VisibleInstanceCount == 0, "A seek retained old storm spray.");
        Require(_visual.GetChild<MeshInstance3D>(0).MaterialOverride == null, "A seek retained the live wetness material.");
        CheckIslandSpray(burst);
        CheckLegacyStormSpray();
        await DrawFrame();
        await CloseFixture();
        GD.Print("Structure and island contacts, 20 baked materials, calm/storm spray, rebase and reset passed.");
        Quit();
    }

    private async Task CloseFixture()
    {
        _impact.QueueFree();
        _visual.QueueFree();
        _sea.QueueFree();
        _camera.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        await DrawFrame();
    }

    private async Task DrawFrame()
    {
        if (RenderingServer.GetRenderingDevice() == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void CheckContour()
    {
        static float SlantedPier(Vector2 point, float height) => point.DistanceTo(new Vector2(0.23f * height, 0f)) - 3.5f;
        const float Crest = 2.5f;
        var initial = new Contact(Vector2.Right * 3.5f, Vector2.Right);
        Require(TryResolveContact(initial, Crest, SlantedPier, out Contact edge), "The higher waterline missed the slanted pier.");
        Require(Mathf.Abs(SlantedPier(edge.Position, Crest)) < 0.05f && edge.Outward.Dot(Vector2.Right) > 0.98f,
            $"Expected the crest-height rim and outward normal, saw {edge}.");
        Require(!TryResolveContact(new(Vector2.Zero, Vector2.Down), Crest, Pillars, out _),
            "The open span acquired a structure contact.");
    }

    private void CheckBakedMaterials()
    {
        foreach (VoyageObstacleKind kind in Enum.GetValues<VoyageObstacleKind>())
        for (int variant = 0; variant <= 1; variant++)
        {
            var obstacle = Fortress with { Kind = kind, Variant = variant };
            if (!obstacle.IsMegastructure) continue;
            foreach (bool proxy in new[] { false, true })
            {
                Node3D model = VoyageStructureKit.CreateVisual(obstacle, proxy);
                Root.AddChild(model);
                PublishTide(model, ProbeTide);
                Require(model.GetChild<MeshInstance3D>(0).MaterialOverride == null, $"{kind}: tide replaced a baked material.");
                model.Free();
            }
        }
    }

    private void Initialize()
    {
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.EnvironmentRate = 1f;
        _sea.SetTideLevel(ProbeTide);
        _camera = new Camera3D { Current = true, Position = At(Fortress.Center + new Vector2(-8f, -48f), 6f) };
        Root.AddChild(_camera);
        _camera.LookAt(At(Fortress.Center, 3f), Vector3.Up);
        _visual = VoyageStructureKit.CreateVisual(Fortress, false);
        _visual.Position = At(Fortress.Center);
        Root.AddChild(_visual);
        _impact = new VoyageStructureImpact();
        Root.AddChild(_impact);
        PublishTide(_visual, ProbeTide);
    }

    private static WaterlineContact[] BuildContour()
    {
        var result = new WaterlineContact[SamplesPerPillar * 2];
        ReadOnlySpan<Vector2> centres = VoyageStructureKit.FortressColumnCenters(0);
        for (int pillar = 0; pillar < centres.Length; pillar++)
        for (int sample = 0; sample < SamplesPerPillar; sample++)
        {
            Vector2 outward = Vector2.Right.Rotated(sample * Mathf.Tau / SamplesPerPillar);
            result[pillar * SamplesPerPillar + sample] = new(centres[pillar] + outward * PillarRadius, outward);
        }
        return result;
    }

    private static float Pillars(Vector2 point, float height) =>
        Mathf.Min(point.DistanceTo(new Vector2(-23f, 0f)), point.DistanceTo(new Vector2(23f, 0f))) - PillarRadius;

    private void Step(WaterlineContact[] contour, AirConditions air)
    {
        float last = _sea.VoyageWaveSeconds;
        _sea._Process(WaveStep);
        _impact.Present(_sea, _camera, _section, _visual.GlobalTransform, contour, air, _sea.VoyageWaveSeconds - last, _visual);
    }

    private MultiMeshInstance3D MeasureStorm(WaterlineContact[] contour)
    {
        _impact.Clear();
        _sea.SetSeaState(Vector2.Right);
        _sea.SetAirVelocity(StormAir.Velocity);
        _sea.SetOffshoreSwell(new(new SwellSource(Vector2.Down, 6.8f, 4.8f, 30f),
            new SwellSource(Vector2.Left, 6.1f, 1.15f, 19f)));
        _sea.RestoreVoyageWaveTime(ProbeTime);
        for (int i = 0; i < StormSteps; i++)
        {
            Step(contour, StormAir);
            var spray = _impact.GetNodeOrNull<MultiMeshInstance3D>("Spray");
            if (spray?.Multimesh.VisibleInstanceCount > 0) return spray;
        }
        throw new InvalidOperationException("Rising storm crests never emitted a structure impact.");
    }

    private void CheckRebase(MultiMeshInstance3D spray, WaterlineContact[] contour)
    {
        var wash = _visual.GetChild<MeshInstance3D>(0).MaterialOverride as ShaderMaterial;
        Require(wash != null, "The storm surface did not bind a per-structure material.");
        Vector3 start = spray.GlobalPosition;
        int count = spray.Multimesh.VisibleInstanceCount;
        Vector3 shift = At(Fortress.Center);
        _visual.Position -= shift;
        _camera.Position -= shift;
        _sea.Position -= shift;
        _sea.SetVoyageOrigin(Fortress.Center);
        _sea.UpdateSurfaceObserver(_camera);
        _impact.Present(_sea, _camera, _section, _visual.GlobalTransform, contour, StormAir, 0f, _visual);
        Require(spray.GlobalPosition.DistanceTo(start - shift) < 0.001f && spray.Multimesh.VisibleInstanceCount == count,
            "Wave-clock freeze or origin rebase displaced a live impact.");
        Require(_visual.GetChild<MeshInstance3D>(0).MaterialOverride == wash, "Rebase replaced the model-local wetness.");
    }

    private void CheckIslandSpray(MultiMeshInstance3D spray)
    {
        var chart = VoyageChart.Load();
        var island = new VoyageWaterline(chart.Coasts.Single(static coast => coast.Id == "kittiwake"));
        var section = island.Section;
        var contacts = new List<WaterlineContact>();
        section.CollectContacts(ProbeTide, contacts);
        var face = contacts.Where(static contact => contact.Outward.Dot(Vector2.Up) > 0.8f)
            .MaxBy(static contact => contact.Steepness);
        _sea.Position = -At(island.Center);
        _sea.SetVoyageOrigin(island.Center);
        _sea.ConfigureVoyageSoundings(chart.DepthAt);
        _sea.SetVoyageShelf(chart.CreateDestinationDepthTexture(), chart.DestinationBedBounds);
        _camera.Position = At(face.Position + face.Outward * 16f, 4f);
        _camera.LookAt(At(face.Position, ProbeTide), Vector3.Up);
        _sea.UpdateSurfaceObserver(_camera);
        _sea.ConfigureVoyageObstacleWater([], null, shores: [island]);
        _sea.RestoreVoyageWaveTime(ProbeTime);
        var contour = contacts.ToArray();
        for (int i = 0; i < StormSteps; i++)
        {
            float last = _sea.VoyageWaveSeconds;
            _sea._Process(WaveStep);
            _impact.Present(_sea, _camera, section, Transform3D.Identity, contour, StormAir, _sea.VoyageWaveSeconds - last);
            if (spray.Multimesh.VisibleInstanceCount is > 0 and <= 7) return;
        }
        throw new InvalidOperationException("Storm crests never emitted spray on Kittiwake's surveyed shore.");
    }

    private void CheckLegacyStormSpray()
    {
        const float StandOffMeters = 180f;
        const int WaveSamples = 320;
        var chart = VoyageChart.Load();
        var island = new VoyageWaterline(chart.Coasts.Single(static coast => coast.Id == "legacy_watch"));
        var swell = OffshoreSwellState.Storm;
        Vector2 shore = new(-50f, 39f);
        _impact.Clear();
        _sea.SetOffshoreSwell(swell);
        _sea.Position = -At(island.Center);
        _sea.SetVoyageOrigin(island.Center);
        _sea.ConfigureVoyageSoundings(chart.DepthAt);
        _sea.ConfigureVoyageObstacleWater([], null, shores: [island]);
        _camera.Position = At(shore - swell.Primary.Heading * StandOffMeters, 26f);
        _camera.LookAt(At(shore, ProbeTide), Vector3.Up);
        _sea.UpdateSurfaceObserver(_camera);
        _sea.RestoreVoyageWaveTime(ProbeTime);
        var contour = new List<WaterlineContact>();
        island.Section.CollectContacts(ProbeTide, contour);
        float strongest = MeasureIslandDrive(island.Section, contour.ToArray(), WaveSamples);
        Require(strongest >= 0.70f, $"Legacy's exposed cliff never produced storm-scale spray at {StandOffMeters} m (peak drive {strongest:F3}).");
        GD.Print($"Legacy storm spray at {StandOffMeters} m: peak drive {strongest:F3}.");
    }

    private float MeasureIslandDrive(IWaterlineSection section, WaterlineContact[] contour, int steps)
    {
        float strongest = 0f;
        for (int i = 0; i < steps; i++)
        {
            float last = _sea.VoyageWaveSeconds;
            _sea._Process(WaveStep);
            _impact.Present(_sea, _camera, section, Transform3D.Identity, contour, StormAir, _sea.VoyageWaveSeconds - last);
            var bursts = _impact.ActiveSpray;
            Require(bursts.Length <= 7, "A cliff impact exceeded the live spray budget.");
            foreach (var burst in bursts) strongest = Mathf.Max(strongest, burst.Power);
        }
        return strongest;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
