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
            point = HullHit(new Vector3(0, 0.60f, 1.6f), new Vector3(side * 2f, 0.60f, 1.6f));
            Require(Near(point.X * side, 1.16f, ContactTolerance), "cockpit coaming blocks from inside");
        }
        float bottom = HullHit(new(0,-2,0.35f), new(0,0.3f,0.35f)).Y;
        Require(Near(bottom, -0.50f, ContactTolerance), "diver contacts the keel");
        var windscreen = HullHit(new(0,1.88f,0), new(0,1.88f,-1.4f));
        Require(Near(windscreen.Z,-0.81f, ContactTolerance), "windscreen blocks walking through the glass");
        Require(_boat.SupportsDeckStance(new(0,0.40f,1.5f)), "the cockpit sole supports walking in a crest");
        Require(!_boat.SupportsDeckStance(new(0,-0.6f,1.5f)), "the keel does not interrupt diving underneath");
        Require(!_boat.SupportsDeckStance(new(0.9f,1.5f,-3.63f)), "the narrow bow does not interrupt swimming outside");
        await VerifySwimmerBlocked();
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
