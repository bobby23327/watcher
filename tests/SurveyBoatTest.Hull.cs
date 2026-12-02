using Godot;
using System.Threading.Tasks;

public partial class SurveyBoatTest
{
    private const float ContactTolerance = 0.06f;

    private async Task VerifyHullShell()
    {
        Place(Vector3.Zero);
        await Drive(2, Vector2.Zero);
        foreach (float side in new[] {-1f, 1f})
        {
            var point = HullHit(new Vector3(side * 2f, 0.04f, 0.35f), new Vector3(0, 0.04f, 0.35f));
            Require(Near(point.X * side, 1.16f, ContactTolerance), "swimmer contacts the flared hull at the waterline");
            point = HullHit(new Vector3(0, 0.60f, 0.35f), new Vector3(side * 2f, 0.60f, 0.35f));
            Require(Near(point.X * side, 1.36f, ContactTolerance), "cockpit coaming blocks from inside");
        }
        float bottom = HullHit(new(0,-2,0.35f), new(0,0.3f,0.35f)).Y;
        Require(Near(bottom, -0.50f, ContactTolerance), "diver contacts the keel");
        var windscreen = HullHit(new(0,1.88f,0), new(0,1.88f,-1.4f));
        Require(Near(windscreen.Z,-0.81f, ContactTolerance), "windscreen blocks walking through the glass");
        VerifyGlazingSeams();
        VerifyHardtopHeadroom();
        foreach (float z in new[] { 0.68f, 1.96f })
            Require(Near(HullHit(new(-0.84f,1.2f,z), new(-0.84f,0.42f,z)).Y, 0.80f, 0.015f),
                "the aft locker supports cargo across its lid");
        Require(_boat.SupportsDeckStance(new(0,0.40f,1.5f)), "the cockpit sole supports walking in a crest");
        Require(!_boat.SupportsDeckStance(new(0,-0.6f,1.5f)), "the keel does not interrupt diving underneath");
        Require(!_boat.SupportsDeckStance(new(0.9f,1.5f,-3.63f)), "the narrow bow does not interrupt swimming outside");
        await VerifySwimmerBlocked();
    }

    private void VerifyGlazingSeams()
    {
        var front = _boat.GetNode<BoatWindscreen>("Deck/Windshield");
        VerifyPaneCollision(front, _boat.GetNode<CollisionShape3D>("ScreenGlass"), BoatWindscreen.PaneSize);
        foreach (var (sideName, side) in new[] { ("Port", -1), ("Starboard", 1) })
        {
            var quarter = _boat.GetNode<MeshInstance3D>($"Deck/{sideName}QuarterWindow");
            Vector2 quarterSize = ((QuadMesh)quarter.Mesh).Size;
            VerifyPaneCollision(quarter, _boat.GetNode<CollisionShape3D>($"{sideName}QuarterGlass"), quarterSize);
            foreach (int end in new[] { -1, 1 })
            {
                var frontEdge = BoatWindscreen.PaneSize * new Vector2(side, end) * 0.5f;
                var sideEdge = quarterSize * new Vector2(-side, end) * 0.5f;
                Require(front.ToGlobal(new(frontEdge.X, frontEdge.Y, 0)).DistanceTo(
                    quarter.ToGlobal(new(sideEdge.X, sideEdge.Y, 0))) < 0.001f,
                    $"{quarter.Name} must meet the front pane at both ends of its frame");
            }
        }
    }

    private static void VerifyPaneCollision(Node3D pane, CollisionShape3D collider, Vector2 paneSize)
    {
        var boxSize = ((BoxShape3D)collider.Shape).Size;
        Require(collider.GlobalTransform.IsEqualApprox(pane.GlobalTransform) && new Vector2(boxSize.X, boxSize.Y) == paneSize,
            $"{collider.Name} must match the pane's position and dimensions.");
    }

    private void VerifyHardtopHeadroom()
    {
        const float SeatedProbeHeight = 2.0f;
        const float MinimumHardtopHeight = 3.12f;
        const float AboveHardtopProbeHeight = 4.0f;
        var seat = _boat.Seat.Position;
        var from = _boat.ToGlobal(seat with { Y = SeatedProbeHeight });
        var to = _boat.ToGlobal(seat with { Y = AboveHardtopProbeHeight });
        float roof = _boat.ToLocal(HullHit(from, to)).Y;
        Require(roof >= MinimumHardtopHeight, $"The hardtop above the helm is too low at {roof:F3}m.");
    }

    private Vector3 HullHit(Vector3 from, Vector3 to)
    {
        using var query = PhysicsRayQueryParameters3D.Create(from, to);
        var result = Root.World3D.DirectSpaceState.IntersectRay(query);
        Require(result.Count > 0 && result["collider"].AsGodotObject() == _boat,
            $"missing hull surface from {from} to {to}");
        return result["position"].AsVector3();
    }

    private async Task VerifySwimmerBlocked()
    {
        var swimmer = GD.Load<PackedScene>(WalkerScene).Instantiate<SurveyWalker>();
        Root.AddChild(swimmer);
        swimmer.ConfigureWater(_ => 0f);
        swimmer.PlaceEye(new Vector3(2.3f, SurveyWalker.EyeHeight - SurveyWalker.WaterlineAtChest, 1.6f));
        for (int i = 0; i < 100; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            _boat.Step(Tick, Vector2.Zero, true);
            swimmer.AdvanceMotion(Vector3.Left, true, false, 0, Tick);
        }
        Require(swimmer.GlobalPosition.X is > 1.40f and < 1.59f, $"swimmer pushed through or missed the side at {swimmer.GlobalPosition.X}");
        swimmer.QueueFree();
    }
}
