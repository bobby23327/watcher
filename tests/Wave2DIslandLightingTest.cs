using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Bridges;
using Watcher.Domain.Stations;

public partial class Wave2DIslandLightingTest : AsyncSceneTest
{
    private const string BridgeScene = "res://world/island/rope_bridge/rope_bridge.tscn";
    private const int BearingsPerTurn = 24;

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Wave 2-D needs Forward+ for material and texture checks.");
        Root.HdrOutputRequested = false;
        CheckOpticalMounts();
        CheckFootprintWash();
        CheckRiggingClock();
        await CheckRiggingSolver();
        CheckHabitatHosts();
        await CheckThreeBayBridge();
        await CheckPaintBudget();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Wave 2-D verified both lighthouse mounts, footprint lookup, storm steps, bake hosts, bridge motion and condition edits, and paint budgeting.");
        Quit();
    }

    private void CheckOpticalMounts()
    {
        var standard = TestTower(1f);
        var watch = TestTower(WindowTowerAccess.Scale);
        for (int i = 0; i < standard.Length; i++)
        {
            var a = standard[i];
            var b = watch[i];
            Require(new Vector3(a.X, a.Y, a.Z).IsEqualApprox(new Vector3(b.X, b.Y, b.Z) / WindowTowerAccess.Scale),
                $"Window post geometry did not scale consistently at bearing {i}: {a} versus {b}.");
            Require(Mathf.IsEqualApprox(a.W, b.W), $"Window transmission changed with mount scale at bearing {i}.");
        }
    }

    private Vector4[] TestTower(float scale)
    {
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        tower.Scale = Vector3.One * scale;
        var beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        var projector = beacon.GetNode<SpotLight3D>("Projector");
        float authoredEnergy = projector.LightEnergy;
        Root.AddChild(tower);
        beacon.SetProcess(false);
        CheckHandoff(beacon, scale);
        var profiles = new Vector4[BearingsPerTurn];
        var sample = TowerWakeSequence.Evaluate(3.6f);
        Require(sample.BeaconBeamGain is > 0f and < 1f, "Expected an active ignition ramp.");
        double step = 60.0 / (beacon.RotationsPerMinute * sample.BeaconRotorSpeedFraction * BearingsPerTurn);
        for (int i = 0; i < profiles.Length; i++)
        {
            SetWarmup(beacon, sample);
            CheckEnergy(projector, beacon, authoredEnergy, sample.BeaconBeamGain);
            beacon._Process(step);
            profiles[i] = CheckEnergy(projector, beacon, authoredEnergy, sample.BeaconBeamGain);
        }
        Require(profiles.Any(profile => profile.W < 0.95f), "The ignition sweep never crossed a window upright.");
        SetWarmup(beacon, TowerWakeSample.Steady);
        CheckEnergy(projector, beacon, authoredEnergy, 1f);
        tower.Free();
        return profiles;
    }

    private static void SetWarmup(LighthouseBeacon beacon, TowerWakeSample sample)
    {
        beacon.Signal.SetWarmupEnvelope(sample.BeaconFilamentGain, sample.BeaconChamberGain, sample.BeaconBeamGain,
            sample.BeaconColorWarmth, sample.BeaconRotorSpeedFraction);
        beacon.RefreshWakeOptics();
    }

    private static Vector4 CheckEnergy(SpotLight3D projector, LighthouseBeacon beacon, float authored, float gain)
    {
        var profile = beacon.BeamScattering.GetShaderParameter("window_post").AsVector4();
        float expected = authored * gain * profile.W;
        Require(Mathf.IsEqualApprox(projector.LightEnergy, expected),
            $"Projector energy {projector.LightEnergy:F3} disagreed with ignition and pane transmission {expected:F3}.");
        return profile;
    }

    private static void CheckHandoff(LighthouseBeacon beacon, float scale)
    {
        var beam = beacon.GetNode<MeshInstance3D>("Beam");
        var hull = (CylinderMesh)beam.Mesh;
        var dimensions = beacon.BeamScattering.GetShaderParameter("beam_shape").AsVector3();
        Require(dimensions.IsEqualApprox(new Vector3(hull.TopRadius, hull.BottomRadius, hull.Height) * scale),
            $"Beam shape is not in world metres at mount scale {scale}.");
        beacon.SetOffshoreHandoff(true);
        float coverage = (hull.Height * 0.5f - beam.CustomAabb.Position.Y) * scale;
        float end = beacon.BeamScattering.GetShaderParameter("offshore_handoff_end").AsSingle();
        Require(end == OffshoreBeam.HandoffEndMeters && coverage >= end && coverage < end + 0.02f,
            $"A {scale}× lighthouse clipped its near beam at {coverage:F3} m for a {end:F0} m handoff.");
    }

    private static void CheckFootprintWash()
    {
        using var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/island/littoral/sediment.gdshader") };
        using var field = new FootprintField();
        field.Bind(material, tidal: true);
        var foot = new Footfall(null, Vector3.Zero, Vector3.Forward, true, 0.5f);
        var overlap = new Vector3(0.25f, 0, 0.25f);
        field.Stamp(overlap, foot, tidal: false);
        field.Stamp(overlap, foot, tidal: true);
        field.Stamp(overlap, foot, tidal: false);
        field.Stamp(overlap + Vector3.Right * 0.5f, foot, tidal: true);
        Require(field.Wash(2.25f, _ => 1f), "Partially flooded prints should still blend.");
        CheckFootprintLinks(material, next: 2, exposedCell: 4);
        Require(!field.Wash(2.5f, _ => 1f), "Fully washed prints should leave the blending set.");
        CheckFootprintLinks(material, next: 1, exposedCell: 0);
    }

    private static void CheckFootprintLinks(ShaderMaterial material, int next, int exposedCell)
    {
        using var cells = material.GetShaderParameter("sole_cells").As<Texture2D>().GetImage();
        using var poses = material.GetShaderParameter("sole_poses").As<Texture2D>().GetImage();
        Require(Mathf.RoundToInt(cells.GetPixel(0, 0).R * 255f) == 3 &&
            Mathf.RoundToInt(cells.GetPixel(1, 0).R * 255f) == exposedCell && poses.GetPixel(2, 2).R == next,
            "Footprint lookup must skip fully washed stamps and preserve surviving links.");
    }

    private static void CheckRiggingClock()
    {
        foreach (int fps in new[] { 20, 60, 240 })
        {
            var clock = new StormRigging.FixedStepClock();
            int steps = 0;
            for (int frame = 0; frame < fps; frame++) steps += clock.Advance(1d / fps).Steps;
            Require(steps == 180 && clock.Advance(0d) == (1f, 0), $"Storm rigging lost wall time at {fps} FPS.");
        }
        var stalled = new StormRigging.FixedStepClock();
        Require(stalled.Advance(2d).Steps == 18 && stalled.Advance(1d / 60d).Steps == 3,
            "A stall should cap storm catch-up and leave a normal following frame.");
    }

    private async Task CheckRiggingSolver()
    {
        var span = new StormSpan(new(0, 4, 0, 1), new(7, 4, 0, 0), new(0.04f, 0.04f, 0.1f, 0), new(0, 0, 1, 0));
        using var slow = new FlutterCompute([span]);
        using var fast = new FlutterCompute([span]);
        DispatchRigging(slow, 20);
        DispatchRigging(fast, 60);
        await DrawFrame();
        using var slowNodes = slow.Positions.GetImage();
        using var fastNodes = fast.Positions.GetImage();
        Require(slowNodes?.GetWidth() == 32 && fastNodes?.GetWidth() == 32, "Missing GPU rigging positions.");
        float difference = 0f;
        for (int i = 0; i < 32; i++)
        {
            var a = slowNodes.GetPixel(i, 0);
            var b = fastNodes.GetPixel(i, 0);
            difference = Mathf.Max(difference, new Vector3(a.R - b.R, a.G - b.G, a.B - b.B).Length());
        }
        Require(difference < 0.002f, $"The GPU rigging solver differed by {difference:F4} m at 20 and 60 FPS.");
        GD.Print($"Storm rigging GPU parity at 20 and 60 FPS: {difference:F5} m maximum node difference.");
    }

    private static void DispatchRigging(FlutterCompute solver, int fps)
    {
        var clock = new StormRigging.FixedStepClock();
        for (int i = 0; i < fps; i++)
        {
            var (phase, steps) = clock.Advance(1d / fps);
            solver.Advance(new(new(5, 0, 15, 0), default, default, default, new(0, 4, 0, phase),
                new(StormRigging.FixedStepClock.StepSeconds, 0, i == 0 ? 1 : 0, steps)));
        }
    }

    private void CheckHabitatHosts()
    {
        var plan = GD.Load<HabitatBakePlan>("res://world/ecology/station.tres");
        plan.Validate();
        var station = GD.Load<PackedScene>(plan.SourceScene).Instantiate<WatchStation>();
        var geometry = BakeHabitat.ReadGeometry(plan, station, Root);
        foreach (var category in Enum.GetValues<HabitatHost>())
            Require(geometry.Faces.Any(entry => entry.Host == category), $"The WATCH bake did not resolve {category} geometry.");
        station.Free();
    }

    private async Task CheckThreeBayBridge()
    {
        var bridge = GD.Load<PackedScene>(BridgeScene).Instantiate<CoastalRopeBridge>();
        var handrail = new HandrailBreakSpec { Position = 0.5f, Side = HandrailSide.Left };
        bridge.Condition = new BridgeConditionProfile { BrokenHandrails = [handrail] };
        bridge.ArticulatedBays = 3;
        bridge.MainAnchor = Vector3.Zero;
        bridge.OuterAnchor = Vector3.Back * 9f;
        bridge.SetWind(new HorizontalWind(0f, 0f));
        Root.AddChild(bridge);
        bridge.SetPhysicsProcess(false);
        CheckBridgeMotion(bridge);
        var center = bridge.GetNode<BridgeDeckBay>("SuspensionAssembly/DeckBay01");
        Require(HasHandrail(center, HandrailSide.Right) && !HasHandrail(center, HandrailSide.Left), "Wrong initial handrail break.");
        handrail.Side = HandrailSide.Right;
        await DrawFrame();
        center = bridge.GetNode<BridgeDeckBay>("SuspensionAssembly/DeckBay01");
        Require(HasHandrail(center, HandrailSide.Left) && !HasHandrail(center, HandrailSide.Right), "Nested damage edit did not rebuild the bridge.");
        bridge.Condition = new BridgeConditionProfile();
        await DrawFrame();
        center = bridge.GetNode<BridgeDeckBay>("SuspensionAssembly/DeckBay01");
        handrail.Side = HandrailSide.Left;
        await DrawFrame();
        Require(center == bridge.GetNode<BridgeDeckBay>("SuspensionAssembly/DeckBay01"), "A replaced condition still rebuilt the bridge.");
        bridge.Free();
    }

    private static void CheckBridgeMotion(CoastalRopeBridge bridge)
    {
        var middle = bridge.SampleDeckPosition(0.5f);
        var landing = bridge.SampleDeckPosition(0.2f);
        bridge.PlantFoot(middle, 1f);
        float lowest = middle.Y;
        for (int i = 0; i < 30; i++)
        {
            bridge._PhysicsProcess(1d / 60d);
            lowest = Mathf.Min(lowest, bridge.SampleDeckPosition(0.5f).Y);
        }
        Require(lowest < middle.Y - 0.005f, "The middle bay ignored the movable solver node underfoot.");
        bridge.SetWind(new HorizontalWind(270f, HorizontalWind.GaleSpeed));
        for (int i = 0; i < 180; i++) bridge._PhysicsProcess(1d / 60d);
        var moved = bridge.SampleDeckPosition(0.5f);
        Require(moved.X > middle.X + 0.015f && bridge.SampleDeckPosition(0.2f).IsEqualApprox(landing),
            "Gale wind should move the middle bay and leave the landing on its bearing.");
        Require(bridge.GetNode<BridgeDeckBay>("SuspensionAssembly/DeckBay01").GlobalPosition.IsEqualApprox(moved),
            "The sampled center and the walking body diverged.");
    }

    private static bool HasHandrail(BridgeDeckBay bay, HandrailSide side) => bay.GetChildren().OfType<SpanContact>().Any(contact =>
        Mathf.IsEqualApprox(((CapsuleShape3D)contact.Shape).Radius, BridgeRopes.HandRope) &&
        (contact.Position.X < 0) == (side == HandrailSide.Left));

    private async Task CheckPaintBudget()
    {
        const int kittiwakeBatches = 233;
        var paint = Root.GetNode<ModelPaint>("ModelPaint");
        var scene = new Node3D();
        Root.AddChild(scene);
        CurrentScene = scene;
        await DrawFrame();
        Require(paint.PendingBindings == 0, "The paint budget fixture must start with an empty queue.");
        var stage = new Node3D { Visible = false };
        var mesh = new BoxMesh { Material = new StandardMaterial3D() };
        var batch = new MultiMesh { Mesh = mesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = 1 };
        for (int i = 0; i < kittiwakeBatches; i++) stage.AddChild(new MultiMeshInstance3D { Multimesh = batch });
        scene.AddChild(stage);
        Require(paint.PendingBindings == kittiwakeBatches, "Expected one initial binding per staged batch.");
        int frames = 0;
        while (paint.PendingBindings > 0)
        {
            int before = paint.PendingBindings;
            await DrawFrame();
            Require(before - paint.PendingBindings is > 0 and <= ModelPaint.InitialBindingsPerFrame,
                "The staged paint queue ignored the per-frame binding budget.");
            frames++;
        }
        GD.Print($"ModelPaint drained {kittiwakeBatches} hidden batches in {frames} frames.");
        CurrentScene = null;
        scene.Free();
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
