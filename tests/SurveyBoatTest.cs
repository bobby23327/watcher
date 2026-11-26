using Godot;
using System;
using System.Threading.Tasks;

public partial class SurveyBoatTest : SceneTree
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const string WalkerScene = "res://game/walker.tscn";
    private const float Tick = 1f / 60f;
    private const float PositionTolerance = 0.12f;
    private static readonly Vector2 Ahead = new(0f, 1f);
    private static readonly Vector2 Astern = new(0f, -1f);

    private SurveyBoat _boat;
    private Vector2 _flow;
    private bool _shoal;

    public override void _Initialize() => CallDeferred(MethodName.Run);

    private async void Run()
    {
        try
        {
            _boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
            Root.AddChild(_boat);
            _boat.Configure(Sample);
            await VerifyHandling();
            await VerifyCollision();
            await VerifyShoal();
            await VerifyAnchor();
            await VerifyDetachedDrift();
            await VerifyDeck();
            _boat.QueueFree();
            await DrainAudio();
            GD.Print("SurveyBoatTest passed: cruise, steering, reverse, collision, shoal, anchor, rebase, remote drift and deck.");
            Quit();
        }
        catch (Exception ex)
        {
            GD.PushError(ex.ToString());
            Quit(1);
        }
    }

    private BoatWater Sample(Vector2 point) => new(0f, _shoal && point.Y < 10f ? 0.15f : 6f, _flow, Vector2.Zero);

    private async Task VerifyHandling()
    {
        Place(new Vector3(0f, 0f, 0f));
        await Drive(265, Ahead);
        Require(Near(_boat.VelocityXZ.Length(), BoatDrive.CruiseMetersPerSecond, 0.02f), "cruise speed");
        float before = _boat.VelocityXZ.Length();
        await Drive(10, Vector2.Zero);
        Require(_boat.VelocityXZ.Length() is > 5f && _boat.VelocityXZ.Length() < before, "neutral has inertia");
        await Drive(50, new Vector2(1f, 1f));
        Require(_boat.GlobalRotation.Y < -0.30f && _boat.GlobalPosition.X > 0.55f, "starboard steering");
        await Drive(330, Astern);
        Require(Near(_boat.VelocityXZ.Length(), BoatDrive.ReverseMetersPerSecond, 0.02f), "reverse speed");
    }

    private async Task VerifyCollision()
    {
        const float WallThickness = 0.25f;
        var wall = new StaticBody3D { Position = new Vector3(0f, 0f, 42f) };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(30f, 6f, WallThickness) } });
        Root.AddChild(wall);
        Place(new Vector3(0f, 0f, 50f));
        await Drive(250, Ahead);
        float impact = _boat.GlobalPosition.Z;
        var bow = _boat.GetNode<CollisionShape3D>("HullSweep/Shape");
        float bowReach = ((BoxShape3D)bow.Shape).Size.Z * 0.5f - bow.Position.Z;
        float expectedContact = wall.Position.Z + WallThickness * 0.5f + bowReach;
        Require(Near(impact, expectedContact, PositionTolerance), $"swept collision at {impact:F2}, expected {expectedContact:F2}");
        await Drive(100, Astern);
        Require(_boat.GlobalPosition.Z > impact + 0.8f, "can reverse away from collision");
        wall.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyShoal()
    {
        _shoal = true;
        Place(new Vector3(0f, 0f, 16f));
        await Drive(190, Ahead);
        float grounded = _boat.GlobalPosition.Z;
        Require(grounded is >= 12.48f and < 12.60f, $"draft clips final step at shore ({grounded:F3})");
        await Drive(100, Astern);
        Require(_boat.GlobalPosition.Z > grounded + 0.8f, "reverse into deeper water");
        _shoal = false;
    }

    private async Task VerifyAnchor()
    {
        Place(new Vector3(0f, 0f, -28f));
        _flow = new Vector2(0.55f, 0f);
        Require(_boat.TryAnchor() && _boat.Mooring == BoatMooring.Anchored, "anchor set");
        var anchor = _boat.AnchorXZ;
        await Drive(1200, Ahead);
        float distance = anchor.DistanceTo(new(_boat.GlobalPosition.X, _boat.GlobalPosition.Z));
        Require(distance <= _boat.AnchorLength + 0.02f && distance > 0.5f, "anchored swing and drive lock");
        Vector2 delta = new(512, -512);
        _boat.Rebase(new Vector3(delta.X, 0f, delta.Y));
        Require(_boat.AnchorXZ.IsEqualApprox(anchor + delta), "anchor rebase");
        Require(_boat.TryAnchor() && _boat.Mooring == BoatMooring.Free, "anchor raised");
        _flow = Vector2.Zero;
    }

    private async Task VerifyDeck()
    {
        Place(new Vector3(0f, 0f, -50f));
        var rider = GD.Load<PackedScene>(WalkerScene).Instantiate<SurveyWalker>();
        Root.AddChild(rider);
        rider.ConfigureWater(_ => 0f);
        rider.PlaceEye(_boat.DeckExit.GlobalPosition + Vector3.Up * SurveyWalker.EyeHeight);
        await Drive(16, Vector2.Zero, rider);
        Require(rider.IsOnFloor(), "deck supports character");
        Vector3 standing = _boat.DeckExit.ToLocal(rider.GlobalPosition);
        await Drive(70, Ahead, rider);
        Vector3 afterward = _boat.DeckExit.ToLocal(rider.GlobalPosition);
        Require(rider.IsOnFloor() && standing.DistanceTo(afterward) < PositionTolerance,
            $"moving deck retains character ({standing.DistanceTo(afterward):F3}m)");
        var shift = new Vector3(-512, 0, 512);
        _boat.Rebase(shift);
        rider.GlobalPosition += shift;
        rider.ResetPhysicsInterpolation();
        await Drive(4, Ahead, rider);
        float displacement = afterward.DistanceTo(_boat.DeckExit.ToLocal(rider.GlobalPosition));
        Require(rider.IsOnFloor() && displacement < PositionTolerance, $"deck rebase retains character ({displacement:F3}m)");
        rider.QueueFree();
    }

    private async Task DrainAudio()
    {
        // Fixed-FPS headless runs can finish before the real-time mixer consumes its stop command.
        const ulong AudioDrainMilliseconds = 55;
        ulong stop = Time.GetTicksMsec() + AudioDrainMilliseconds;
        do await ToSignal(this, SignalName.ProcessFrame);
        while (Time.GetTicksMsec() < stop);
    }

    private async Task VerifyDetachedDrift()
    {
        Place(new Vector3(0f, 0f, 24f));
        _flow = new Vector2(0.55f, 0f);
        await Drive(25, Ahead, nearby: false);
        Require(Mathf.IsZeroApprox(_boat.GlobalPosition.X), "detached boat skips full-rate simulation");
        await Drive(70, Ahead, nearby: false);
        Require(_boat.GlobalPosition.X > 0.5f && Mathf.IsEqualApprox(_boat.GlobalPosition.Z, 24f),
            "detached boat drifts without accepting drive input");
        _flow = Vector2.Zero;
    }

    private async Task Drive(int steps, Vector2 input, SurveyWalker rider = null, bool nearby = true)
    {
        for (int i = 0; i < steps; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            _boat.Step(Tick, input, nearby);
            rider?.AdvanceMotion(Vector3.Zero, false, false, 0f, Tick);
        }
    }

    private void Place(Vector3 at) => _boat.Place(at, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
    private static bool Near(float a, float b, float tolerance) => Mathf.Abs(a - b) <= tolerance;
    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException($"SurveyBoatTest failed: {detail}");
    }
}
