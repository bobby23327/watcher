using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class PlayerContactTest : AsyncSceneTest
{
    private SurveyWalker _walker;
    private const float Tick = 1f / 60f;

    protected override async Task RunTest()
    {
        _walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(_walker);
        await CheckShapeSurface();
        await CheckTurnedSurveyFootsteps();
        await CheckWallAndFloorLanding();
        await CheckChain();
        await CheckHandrope();
        _walker.QueueFree();
        GD.Print("Player contact checks passed.");
        Quit();
    }

    private partial class LandingProbe : StaticBody3D, IPlayerContactReceiver
    {
        public int Contacts { get; private set; }
        public int Landings { get; private set; }

        public void OnPlayerContact(PlayerContact contact)
        {
            Contacts++;
            if (contact.IsLanding) Landings++;
        }
    }

    private LandingProbe AddProbe(Vector3 position, Vector3 size)
    {
        var body = new LandingProbe { Position = position };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        Root.AddChild(body);
        return body;
    }

    private async Task CheckShapeSurface()
    {
        var ground = AddProbe(Vector3.Zero, Vector3.One);
        ground.SetMeta(GroundSurface.Metadata, new GroundSurface { Acoustics = SurfaceAcoustics.Stone, SupportsStranding = true });
        var timber = new CollisionShape3D { Position = Vector3.Right * 2, Shape = new BoxShape3D() };
        timber.SetMeta(GroundSurface.Metadata, new GroundSurface { Acoustics = SurfaceAcoustics.Wood });
        ground.AddChild(timber);
        await ToSignal(this, SignalName.PhysicsFrame);
        foreach (Node3D shape in ground.GetChildren())
        {
            var center = shape.GlobalPosition;
            using var ray = PhysicsRayQueryParameters3D.Create(center + Vector3.Up, center + Vector3.Down);
            using var hit = ground.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            Require(hit.Count != 0, "The material probe missed its floor.");
            var source = SurfaceHit.FromRay(hit).MaterialSource;
            var expected = shape == timber ? SurfaceAcoustics.Wood : SurfaceAcoustics.Stone;
            Require(GroundSurface.AcousticsAt(source) == expected, "One shape selected another shape's ground acoustics.");
            Require(GroundSurface.SupportsCargo(source) == (shape != timber), "Shape cargo support diverged from the ground declaration.");
        }
        ground.Free();
    }

    private async Task CheckTurnedSurveyFootsteps()
    {
        var floor = AddProbe(Vector3.Down * 0.1f, new Vector3(12, 0.2f, 12));
        var camera = GD.Load<PackedScene>("res://survey/survey_camera.tscn").Instantiate<SurveyCamera>();
        camera.Rotation = Vector3.Up * 0.3f;
        Root.AddChild(camera);
        camera.ToggleFlight();
        camera.Camera.GlobalPosition = Vector3.Up * (SurveyWalker.EyeHeight + 0.05f);
        camera.ToggleWalk();
        using var turn = new InputEventMouseMotion { Relative = new Vector2(230, 45) };
        camera._UnhandledInput(turn);
        var forward = (-camera.Camera.GlobalBasis.Z).Slide(Vector3.Up).Normalized();
        int steps = 0;
        bool aligned = true;
        void CheckFoot(Footfall foot)
        {
            var offset = (foot.Position - camera.Walker.GlobalPosition).Dot(forward.Cross(Vector3.Up));
            aligned &= foot.Forward.IsEqualApprox(forward) && (foot.Left ? -offset : offset) > 0.05f;
            steps++;
        }
        camera.Walker.Planted += CheckFoot;
        Input.ActionPress("survey_forward");
        for (int i = 0; i < 120 && steps < 2; i++) await ToSignal(this, SignalName.PhysicsFrame);
        Input.ActionRelease("survey_forward");
        camera.Walker.Planted -= CheckFoot;
        var travel = camera.Walker.GlobalPosition.Slide(Vector3.Up).Normalized();
        Require(steps == 2 && aligned && travel.Dot(forward) > 0.999f, "Survey motion, boot heading or alternating soles diverged from the lens.");
        camera.Free();
        floor.Free();
    }

    private async Task CheckWallAndFloorLanding()
    {
        var floor = AddProbe(Vector3.Down * 0.1f, new Vector3(4, 0.2f, 4));
        var wall = AddProbe(new Vector3(0.45f, 1, 0), new Vector3(0.2f, 2, 3));
        _walker.PlaceEye(Vector3.Up * (SurveyWalker.EyeHeight + 0.3f));
        _walker.Velocity = new Vector3(10, -20, 0);
        await Step(Vector3.Right);
        Require(_walker.IsOnFloor() && floor.Landings == 1, "A wall/floor collision did not report one floor landing.");
        Require(wall.Contacts > 0 && wall.Landings == 0, "Landing marked a simultaneous wall collision.");
        await Step(Vector3.Right);
        Require(floor.Landings == 1, "A sustained contact repeated the landing.");
        floor.Free();
        wall.Free();
    }

    private async Task CheckChain()
    {
        var route = GD.Load<PackedScene>("res://world/island/routes/east.tscn").Instantiate<Node3D>();
        route.RotateY(0.65f);
        route.Position = new Vector3(12, 3, 7);
        Root.AddChild(route);
        var railing = route.GetNode<ChainRailing>("IronBollardsAndChain");
        var chains = railing.GetChildren().OfType<RailingChain>().ToArray();
        var spans = Linework.ChainSpans(railing.Route).ToArray();
        int i = Array.FindIndex(spans, s => s.Start.DistanceTo(s.End) > 2);
        var (a, b) = spans[i];
        var outward = route.GlobalBasis * Vector3.Up.Cross(b - a).Normalized();
        var contact = chains[i].GetChildren().OfType<SpanContact>().ElementAt(1);
        var links = railing.GetNode<MultiMeshInstance3D>("ChainLinksNear");
        var neighbour = chains[(i + 1) % chains.Length].GetChildren().OfType<SpanContact>().First();
        var fixedPosition = neighbour.GlobalPosition;
        var center = route.ToGlobal((a + b) * 0.5f);
        await CheckPush("chain", contact, center - outward * 0.8f - Vector3.Up * 0.78f, outward, () =>
        {
            var material = (ShaderMaterial)links.MaterialOverride;
            var texture = material.GetShaderParameter("chain_spans").As<ImageTexture>();
            using var state = texture.GetImage();
            var point = (ReadPoint(state, 0, i) + ReadPoint(state, 1, i)) * 0.5f + ReadPoint(state, 2, i);
            Require(Mathf.Abs((links.ToGlobal(point) - EndOfCapsule(contact)).Dot(outward)) < 0.009f,
                "Uploaded chain curve and guard diverged.");
            Require(links.Multimesh.GetInstanceTransform(0).IsEqualApprox(Transform3D.Identity), "A ring used a CPU instance pose.");
        });
        Require(neighbour.GlobalPosition.IsEqualApprox(fixedPosition), "An untouched span moved.");
        await CheckWindAndContact(chains[i], contact, center - outward * 0.8f - Vector3.Up * 0.78f, outward);
        route.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task CheckWindAndContact(RailingChain chain, SpanContact contact, Vector3 feet, Vector3 outward)
    {
        var calm = EndOfCapsule(contact);
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-outward.X, outward.Z)), 360);
        chain.SetWind(new HorizontalWind(bearing, HorizontalWind.GaleSpeed));
        for (int i = 0; i < 90; i++) await Step(Vector3.Zero);
        var held = EndOfCapsule(contact);
        Require((held - calm).Dot(outward) > 0.008f, "The wind did not load the chain before contact.");
        chain.EnvironmentRate = 0;
        await CheckPush("wind-loaded chain", contact, feet, outward);
        Require(EndOfCapsule(contact).DistanceTo(held) < 0.002f, "Contact erased the paused wind load.");
    }

    private async Task CheckHandrope()
    {
        var bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        bridge.EnvironmentRate = 0;
        Root.AddChild(bridge);
        var bay = bridge.GetNode<AnimatableBody3D>("SuspensionAssembly/DeckBay04");
        var hand = bay.GetChildren().OfType<SpanContact>()
            .Where(c => Mathf.IsEqualApprox(((CapsuleShape3D)c.Shape).Radius, BridgeRopes.HandRope)).ElementAt(2);
        var start = bridge.SampleDeckPosition(4.5f / bridge.ArticulatedBays) + Vector3.Up * 0.05f;
        var outward = Vector3.Up.Cross(bridge.OuterAnchor - bridge.MainAnchor).Normalized();
        await CheckPush("handrope", hand, start, outward);
        await CheckActualDeckSupport(bridge);
        bridge.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task CheckActualDeckSupport(CoastalRopeBridge bridge)
    {
        var center = bridge.SampleDeckPosition(0.5f);
        var ledge = new StaticBody3D { Position = center + Vector3.Up * 0.09f };
        ledge.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2, 0.04f, 2) } });
        Root.AddChild(ledge);
        _walker.SetLoadBearing(true);
        _walker.PlaceEye(center + Vector3.Up * (SurveyWalker.EyeHeight + 0.18f));
        for (int i = 0; i < 60; i++) await Step(Vector3.Zero);
        Require(FootContacts.TryFloor(_walker, out var floor) && floor.Collider == ledge, "Walker missed the overlapping ledge.");
        Require(bridge.RiderLoad < 0.01f, "A neighbouring floor transmitted weight to the bridge.");
        ledge.Free();
        for (int i = 0; i < 90; i++) await Step(Vector3.Zero);
        Require(bridge.RiderLoad > 0.9f, "The bridge did not take the weight after the ledge was removed.");
        _walker.SetLoadBearing(false);
        for (int i = 0; i < 60; i++) await Step(Vector3.Zero);
        Require(bridge.RiderLoad < 0.01f, "Releasing the actor retained its weight on the bridge.");
    }

    private static Vector3 EndOfCapsule(SpanContact contact)
    {
        var capsule = (CapsuleShape3D)contact.Shape;
        return contact.ToGlobal(Vector3.Up * (capsule.Height * 0.5f - capsule.Radius));
    }

    private static Vector3 ReadPoint(Image state, int column, int row)
    {
        var value = state.GetPixel(column, row);
        return new Vector3(value.R, value.G, value.B);
    }

    private async Task CheckPush(string label, SpanContact contact, Vector3 feet, Vector3 outward, Action checkDrawing = null)
    {
        _walker.PlaceEye(feet + Vector3.Up * SurveyWalker.EyeHeight);
        var rest = EndOfCapsule(contact);
        for (int i = 0; i < 15; i++) await Step(Vector3.Zero);
        Require(EndOfCapsule(contact).DistanceTo(rest) < 0.002f, $"Idle {label} moved before contact.");
        float peak = 0;
        for (int i = 0; i < 75; i++)
        {
            await Step(outward);
            peak = Mathf.Max(peak, (EndOfCapsule(contact) - rest).Dot(outward));
        }
        Require(peak > 0.025f && peak < 0.16f, $"{label} yielded {peak:F3} m.");
        Require(_walker.IsOnFloor() && (_walker.GlobalPosition - rest).Dot(outward) < 0, $"{label} lost containment.");
        if (DisplayServer.GetName() != "headless") checkDrawing?.Invoke();
        _walker.PlaceEye(feet + Vector3.Up * SurveyWalker.EyeHeight);
        for (int i = 0; i < 140; i++) await Step(Vector3.Zero);
        Require(EndOfCapsule(contact).DistanceTo(rest) < 0.002f, $"{label} did not return to rest.");
        GD.Print($"{label} gave {peak:F3} m under the walking capsule and returned to rest.");
    }

    private async Task Step(Vector3 heading)
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        _walker.AdvanceMotion(heading, false, false, 0, Tick);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
