using Godot;
using System;
using System.Reflection;
using System.Threading.Tasks;

public partial class GullWingClearanceTest : AsyncSceneTest
{
    private const float WallHalfExtentMeters = 1f;
    private const float GapMeters = 0.035f;
    private const float FlightStepMeters = 0.20f;
    private const float FlightSpeed = 6f;
    private const float PocketHalfWidth = 1.06f, WallThickness = 0.5f;
    private const int EscapeSteps = 24;
    private const double EscapeStep = 1.0 / EscapeSteps;
    private static readonly Vector3 Pocket = new(0, 50, 0);

    protected override async Task RunTest()
    {
        var flock = new Gulls();
        var obstacle = new StaticBody3D();
        obstacle.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * (2 * WallHalfExtentMeters) } });
        Root.AddChild(obstacle);
        Root.AddChild(flock);
        AddFlightPocket(obstacle);
        flock.SetPhysicsProcess(false);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        try
        {
            VerifyWingTravel(flock);
            flock._PhysicsProcess(EscapeStep);
            VerifyRetreat(flock, 1);
            VerifyRetreat(flock, 20);
        }
        finally
        {
            flock.Free();
            obstacle.Free();
        }
        Quit();
    }

    private static void VerifyWingTravel(Gulls flock)
    {
        var start = Vector3.Left * (WallHalfExtentMeters + GullModel.HalfSpan + GapMeters);
        var space = flock.GetWorld3D().DirectSpaceState;
        float inward = flock.WingTravelFraction(space, start, Vector3.Right * FlightStepMeters);
        float outward = flock.WingTravelFraction(space, start, Vector3.Left * FlightStepMeters);
        if (inward <= 0 || inward * FlightStepMeters > GapMeters || outward != 1f)
            throw new InvalidOperationException($"Incorrect wing clearance inside safety margin: inward {inward}, outward {outward}.");
        GD.Print($"Wing sweep within clearance envelope: inward {inward:F3}, outward {outward:F3}.");
    }

    private static void AddFlightPocket(StaticBody3D obstacle)
    {
        const float walls = PocketHalfWidth + WallThickness / 2;
        var across = new Vector3(WallThickness, 4, 6);
        var above = new Vector3(4, WallThickness, 6);
        AddWall(obstacle, new(0, 0, walls), new(4, 4, WallThickness));
        AddWall(obstacle, new(walls, 0, -2), across);
        AddWall(obstacle, new(-walls, 0, -2), across);
        AddWall(obstacle, new(0, walls, -2), above);
        AddWall(obstacle, new(0, -walls, -2), above);
    }

    private static void AddWall(StaticBody3D obstacle, Vector3 offset, Vector3 size) =>
        obstacle.AddChild(new CollisionShape3D { Position = Pocket + offset, Shape = new BoxShape3D { Size = size } });

    private static void VerifyRetreat(Gulls flock, float rate)
    {
        var birds = (Array)RequireField(typeof(Gulls), "_birds").GetValue(flock);
        var bird = birds.GetValue(0);
        var type = bird.GetType();
        RequireField(type, "Position").SetValue(bird, Pocket);
        RequireField(type, "Heading").SetValue(bird, Vector3.Back);
        RequireField(type, "AirVelocity").SetValue(bird, Vector3.Back * FlightSpeed);
        RequireField(type, "CruiseAir").SetValue(bird, Vector3.Back * FlightSpeed);
        RequireField(type, "RestIn").SetValue(bird, float.PositiveInfinity);
        var initial = birds.GetValue(0);
        birds.SetValue(bird, 0);
        flock.EnvironmentRate = rate;
        float retreat = MeasureRetreat(flock, rate);
        birds.SetValue(initial, 0);
        if (retreat < GullModel.HalfSpan)
            throw new InvalidOperationException($"Gull retreated only {retreat:F3} m from the blocked pocket at {rate}x.");
        GD.Print($"Gull retreated {retreat:F3} m from the blocked pocket at {rate}x.");
    }

    private static float MeasureRetreat(Gulls flock, float rate)
    {
        const float contactTolerance = 0.01f;
        float farthest = 0;
        for (int i = 0; i < EscapeSteps; i++)
        {
            flock._PhysicsProcess(EscapeStep / rate);
            float retreat = Pocket.Z - flock.Observe(0).Position.Z;
            if (retreat < -(PocketHalfWidth - GullModel.HalfSpan + contactTolerance))
                throw new InvalidOperationException($"Gull crossed the front wall at {rate}x.");
            farthest = Mathf.Max(farthest, retreat);
        }
        return farthest;
    }

    private static FieldInfo RequireField(Type type, string name) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(type.FullName, name);
}
