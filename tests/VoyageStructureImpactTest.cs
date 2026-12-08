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
        Require(burst.Multimesh.VisibleInstanceCount is > 0 and <= BurstBudget, "Storm spray exceeded its live burst budget.");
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
        CheckShoalIslandsFairAndStorm();
        CheckUnifiedMegastructuresAndReefs();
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
            if (spray.Multimesh.VisibleInstanceCount is > 0 and <= BurstBudget) return;
        }
        throw new InvalidOperationException("Storm crests never emitted spray on Kittiwake's surveyed shore.");
    }

    private void CheckShoalIslandsFairAndStorm()
    {
        var chart = VoyageChart.Load();
        foreach (string id in new[] { "kittiwake", "spit_shoal", "wrack_cove", "shoal_atoll" })
            CheckSingleShoalIsland(chart, id);
    }

    private void CheckSingleShoalIsland(VoyageChart chart, string id)
    {
        const int Samples = 180;
        var fairSwell = OffshoreSwellState.Fair;
        var fairAir = new AirConditions(0f, 6.5f, 0f);
        var island = new VoyageWaterline(chart.Coasts.Single(coast => coast.Id == id));
        var contour = new List<WaterlineContact>();
        island.Section.CollectContacts(ProbeTide, contour);
        var windward = contour.MaxBy(contact => -contact.Outward.Dot(fairSwell.Primary.Heading));
        _sea.Position = -At(island.Center);
        _sea.SetVoyageOrigin(island.Center);
        _sea.ConfigureVoyageSoundings(chart.DepthAt);
        _sea.SetVoyageShelf(chart.CreateDestinationDepthTexture(), chart.DestinationBedBounds);
        _camera.Position = At(windward.Position + windward.Outward * 42f, 8f);
        _camera.LookAt(At(windward.Position, ProbeTide), Vector3.Up);
        _sea.UpdateSurfaceObserver(_camera);
        _sea.ConfigureVoyageObstacleWater([], null, shores: [island]);
        var contacts = contour.ToArray();

        var (fairPeak, fairMaxActive, fairActiveTicks, _) = MeasureIslandActivity(
            island.Section, contacts, Vector2.Zero, fairSwell, fairAir, Samples);
        Require(fairMaxActive >= 2 && fairActiveTicks >= Samples / 3,
            $"{id} fair surf was too sparse (maxActive={fairMaxActive}, activeTicks={fairActiveTicks}/{Samples}, peak={fairPeak:F3}).");
        var (stormPeak, stormMaxActive, stormActiveTicks, stormSpume) = MeasureIslandActivity(
            island.Section, contacts, Vector2.Right, OffshoreSwellState.Storm, StormAir, Samples);
        Require(stormMaxActive >= 4 && stormActiveTicks >= Samples / 2 && stormPeak >= 0.45f && stormSpume > 0.05f,
            $"{id} storm surf failed (maxActive={stormMaxActive}, activeTicks={stormActiveTicks}/{Samples}, peak={stormPeak:F3}, spume={stormSpume:F3}).");
        var (_, calmMaxActive, _, _) = MeasureIslandActivity(
            island.Section, contacts, Vector2.Down, OffshoreSwellState.Calm, default, CalmSteps);
        Require(calmMaxActive == 0, $"{id} emitted spray in dead calm ({calmMaxActive}).");
        GD.Print($"{id} surf: fair maxActive={fairMaxActive} ({fairActiveTicks}/{Samples}), storm maxActive={stormMaxActive} peak={stormPeak:F3} spume={stormSpume:F3}.");
    }

    private void CheckUnifiedMegastructuresAndReefs()
    {
        var chart = VoyageChart.Load();
        CheckUnifiedMegastructure(chart, VoyageObstacleKind.Fortress);
        CheckUnifiedMegastructure(chart, VoyageObstacleKind.Dam);
        CheckUnifiedReef(chart, VoyageObstacleKind.BasaltArch);
        CheckUnifiedReef(chart, VoyageObstacleKind.BreathingReef);
        CheckUnifiedReef(chart, VoyageObstacleKind.Magnetite);
        CheckUnifiedReef(chart, VoyageObstacleKind.Blowhole);
    }

    private void CheckUnifiedMegastructure(VoyageChart chart, VoyageObstacleKind kind)
    {
        const int Samples = 160;
        var obstacle = chart.Obstacles.First(item => item.Kind == kind);
        var section = VoyageStructureWaterline.Load(obstacle);
        var contacts = new List<WaterlineContact>();
        section.CollectContacts(ProbeTide, contacts);
        Require(contacts.Count > 10 && contacts.All(static c => float.IsFinite(c.Steepness) && c.Steepness is >= 0.15f and <= 1f),
            $"{obstacle.Id} contacts had invalid steepness.");
        var swell = OffshoreSwellState.Storm;
        var windward = contacts.MaxBy(c => -obstacle.DirectionToChart(c.Outward).Dot(swell.Primary.Heading));
        var pose = new Transform3D(Basis.Identity.Rotated(Vector3.Up, obstacle.Yaw), Vector3.Zero);
        _sea.Position = -At(obstacle.Center);
        _sea.SetVoyageOrigin(obstacle.Center);
        _sea.ConfigureVoyageSoundings(chart.DepthAt);
        _sea.ConfigureVoyageObstacleWater([obstacle], VoyageReefKit.BedElevation);
        Vector3 target = pose * At(windward.Position, ProbeTide);
        Vector3 outward = pose.Basis * At(windward.Outward);
        _camera.Position = target + outward * 48f + Vector3.Up * 10f;
        _camera.LookAt(target, Vector3.Up);
        _sea.UpdateSurfaceObserver(_camera);
        var array = contacts.ToArray();
        var (peak, maxActive, activeTicks, spume) = MeasureTargetActivity(
            section, pose, array, Vector2.Right, swell, StormAir, Samples);
        Require(maxActive >= 3 && activeTicks >= Samples / 2 && peak >= 0.50f && spume > 0.15f,
            $"{obstacle.Id} megastructure storm surf failed (maxActive={maxActive}, activeTicks={activeTicks}/{Samples}, peak={peak:F3}, spume={spume:F3}).");
        var (_, calmActive, _, _) = MeasureTargetActivity(
            section, pose, array, Vector2.Down, OffshoreSwellState.Calm, default, CalmSteps);
        Require(calmActive == 0, $"{obstacle.Id} emitted spray in dead calm ({calmActive}).");
        GD.Print($"{obstacle.Id} megastructure surf: storm maxActive={maxActive} ({activeTicks}/{Samples}) peak={peak:F3} spume={spume:F3}.");
    }

    private void CheckUnifiedReef(VoyageChart chart, VoyageObstacleKind kind)
    {
        const int Samples = 160;
        var obstacle = chart.Obstacles.First(item => item.Kind == kind);
        var section = VoyageReefKit.Waterline(obstacle);
        float tide = kind == VoyageObstacleKind.BreathingReef ? -0.35f : ProbeTide;
        var contacts = new List<WaterlineContact>();
        section.CollectContacts(tide, contacts);
        Require(contacts.Count >= 8, $"{obstacle.Id} reef waterline produced too few contacts ({contacts.Count}) at tide {tide}.");
        var swell = OffshoreSwellState.Storm;
        var windward = contacts.MaxBy(c => -obstacle.DirectionToChart(c.Outward).Dot(swell.Primary.Heading));
        var pose = new Transform3D(Basis.Identity.Rotated(Vector3.Up, obstacle.Yaw), Vector3.Zero);
        _sea.SetTideLevel(tide);
        _sea.Position = -At(obstacle.Center);
        _sea.SetVoyageOrigin(obstacle.Center);
        _sea.ConfigureVoyageSoundings(chart.DepthAt);
        _sea.ConfigureVoyageObstacleWater([obstacle], VoyageReefKit.BedElevation);
        Vector3 target = pose * At(windward.Position, tide);
        Vector3 outward = pose.Basis * At(windward.Outward);
        _camera.Position = target + outward * 44f + Vector3.Up * 9f;
        _camera.LookAt(target, Vector3.Up);
        _sea.UpdateSurfaceObserver(_camera);
        var array = contacts.ToArray();
        var (peak, maxActive, activeTicks, spume) = MeasureTargetActivity(
            section, pose, array, Vector2.Right, swell, StormAir, Samples);
        _sea.SetTideLevel(ProbeTide);
        Require(maxActive >= 2 && activeTicks >= Samples / 3 && peak >= 0.42f && spume > 0.05f,
            $"{obstacle.Id} reef storm surf failed (maxActive={maxActive}, activeTicks={activeTicks}/{Samples}, peak={peak:F3}, spume={spume:F3}).");
        var (_, calmActive, _, _) = MeasureTargetActivity(
            section, pose, array, Vector2.Down, OffshoreSwellState.Calm, default, CalmSteps);
        Require(calmActive == 0, $"{obstacle.Id} reef emitted spray in dead calm ({calmActive}).");
        GD.Print($"{obstacle.Id} reef surf: contacts={contacts.Count}, storm maxActive={maxActive} ({activeTicks}/{Samples}) peak={peak:F3} spume={spume:F3}.");
    }

    private (float PeakDrive, int MaxActive, int ActiveTicks, float PeakSpume) MeasureIslandActivity(
        IWaterlineSection section, WaterlineContact[] contour, Vector2 seaState, OffshoreSwellState swell, AirConditions air, int steps) =>
        MeasureTargetActivity(section, Transform3D.Identity, contour, seaState, swell, air, steps);

    private (float PeakDrive, int MaxActive, int ActiveTicks, float PeakSpume) MeasureTargetActivity(
        IWaterlineSection section, Transform3D pose, WaterlineContact[] contour, Vector2 seaState,
        OffshoreSwellState swell, AirConditions air, int steps)
    {
        _impact.Clear();
        _sea.SetSeaState(seaState);
        _sea.SetAirVelocity(air.Velocity);
        _sea.SetOffshoreSwell(swell);
        _sea.RestoreVoyageWaveTime(ProbeTime);
        float peakDrive = 0f, peakSpume = 0f;
        int maxActive = 0, activeTicks = 0;
        for (int i = 0; i < steps; i++)
        {
            float last = _sea.VoyageWaveSeconds;
            _sea._Process(WaveStep);
            _impact.Present(_sea, _camera, section, pose, contour, air, _sea.VoyageWaveSeconds - last);
            var bursts = _impact.ActiveSpray;
            Require(bursts.Length <= BurstBudget, "A waterline impact exceeded the live spray budget.");
            if (bursts.Length > 0) activeTicks++;
            if (bursts.Length > maxActive) maxActive = bursts.Length;
            foreach (var burst in bursts)
            {
                peakDrive = Mathf.Max(peakDrive, burst.Power);
                peakSpume = Mathf.Max(peakSpume, burst.Spume);
            }
        }
        return (peakDrive, maxActive, activeTicks, peakSpume);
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
        var (strongest, maxActive, _, peakSpume) = MeasureIslandActivity(
            island.Section, contour.ToArray(), Vector2.Right, swell, StormAir, WaveSamples);
        Require(strongest >= 0.70f && maxActive >= 4 && peakSpume >= 0.40f,
            $"Legacy's exposed cliff never produced storm-scale spray at {StandOffMeters} m (peak drive {strongest:F3}, maxActive {maxActive}, spume {peakSpume:F3}).");
        GD.Print($"Legacy storm spray at {StandOffMeters} m: peak drive {strongest:F3}, maxActive {maxActive}, peak spume {peakSpume:F3}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
