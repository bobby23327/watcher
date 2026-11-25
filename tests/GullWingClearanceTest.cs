using Godot;
using System;
using System.Threading.Tasks;

public partial class GullWingClearanceTest : AsyncSceneTest
{
    private const float WallHalfExtentMeters = 1f;
    private const float GapMeters = 0.035f;
    private const float FlightStepMeters = 0.20f;

    protected override async Task RunTest()
    {
        var flock = new Gulls();
        var obstacle = new StaticBody3D();
        obstacle.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * (2 * WallHalfExtentMeters) } });
        Root.AddChild(obstacle);
        Root.AddChild(flock);
        flock.SetPhysicsProcess(false);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        try
        {
            var start = Vector3.Left * (WallHalfExtentMeters + GullModel.HalfSpan + GapMeters);
            var space = obstacle.GetWorld3D().DirectSpaceState;
            float inward = flock.WingTravelFraction(space, start, Vector3.Right * FlightStepMeters);
            float outward = flock.WingTravelFraction(space, start, Vector3.Left * FlightStepMeters);
            if (inward <= 0 || inward * FlightStepMeters > GapMeters || outward != 1f)
                throw new InvalidOperationException($"Incorrect wing clearance inside safety margin: inward {inward}, outward {outward}.");
            GD.Print($"Wing sweep within clearance envelope: inward {inward:F3}, outward {outward:F3}.");
        }
        finally
        {
            flock.Free();
            obstacle.Free();
        }
        Quit();
    }
}
