using Godot;
using System;
using System.Threading.Tasks;

public partial class SurveyBoatTest
{
    private const float HazardShoalEdge = 10f;
    private static readonly Vector2 HardStarboard = new(1f, 1f);

    private bool IsHazardShoal(Vector2 point) => _seabed == Seabed.HazardShoal && point.Y < HazardShoalEdge;

    private async Task VerifyHazards()
    {
        Require(_boat.HazardFault == default, "ordinary shoals do not stall the engine");
        await VerifyHazardGrounding();
        await VerifyHazardRecovery();
        await VerifyHazardSnapshot();
        await VerifyMechanicalFault();
        await VerifyHazardImpulse();
    }

    private async Task VerifyHazardGrounding()
    {
        _seabed = Seabed.HazardShoal;
        _boat.Place(new(0f, 0f, 14.2f), 0f, Vector2.Up * 0.55f, BoatMooring.Free, Vector2.Zero, 0f);
        await Drive(120, new Vector2(0f, BoatDrive.ThrottleForSpeed(0.55f)));
        Require(_boat.HazardFault == default && Near(_boat.GlobalPosition.Z, 13.57f, 0.03f),
            "slow grounding at a hazard shoal keeps propulsion available");

        _boat.Place(new(0f, 0f, 16f), 0f, Vector2.Up * BoatDrive.CruiseMetersPerSecond,
            BoatMooring.Free, Vector2.Zero, 0f);
        await Drive(32, Ahead);
        Require(_boat.HazardFault.Stage == VoyageBoatFaultStage.Stalled
            && _boat.WakeInput.Throttle == 0f && _boat.WakeInput.WashStrength == 0f,
            "heavy shoal grounding stalls the engine and stops new propeller wash");
        Require(Near(_boat.GlobalPosition.Z, 13.57f, 0.03f), "heavy grounding keeps the hull clearance constraint");
        _seabed = Seabed.OpenWater;
        _boat.RestoreHazardFault(default);
    }

    private async Task VerifyHazardRecovery()
    {
        const ulong StallingPulse = 1;
        var engine = _boat.GetNode<AudioStreamPlayer3D>("Deck/Feedback/Engine");
        Place(Vector3.Zero);
        await Drive(160, Ahead);
        Require(engine.Playing && _boat.WakeInput.WashStrength > 0.9f, "normal propulsion runs the engine and propeller wash");
        Require(_boat.ApplyHazardImpulse(StallingPulse, Vector3.Up * 0.05f, _boat.ToGlobal(_boat.CenterOfMass), stall: true)
            && _boat.HazardFault == new VoyageBoatFault(VoyageBoatFaultStage.Stalled, 2f), "a hit stalls for two seconds");

        await Drive(50, HardStarboard);
        var fault = _boat.HazardFault;
        Require(_boat.VelocityXZ.Length() > 3f && _boat.GlobalRotation.Y < -0.12f,
            "the stalled launch coasts and retains water-relative steering at speed");
        Require(!engine.Playing && _boat.WakeInput.Throttle == 0f && _boat.WakeInput.WashStrength == 0f,
            "the stalled motor stays quiet and the propeller wash stops as the hull coasts");
        _boat.Rebase(new Vector3(512f, 0f, -512f));
        Require(_boat.HazardFault == fault, "origin migration preserves fault timing");
        Require(!_boat.ApplyHazardImpulse(StallingPulse, Vector3.Up, _boat.GlobalPosition, stall: true)
            && _boat.HazardFault == fault, "repeated pulses preserve the remaining stall time");

        await ToSignal(this, SignalName.PhysicsFrame);
        Place(Vector3.Zero);
        await Drive(70, HardStarboard);
        Require(_boat.VelocityXZ.Length() < 0.01f && Mathf.Abs(_boat.GlobalRotation.Y) < 0.01f,
            $"steering a stopped, stalled launch has no propeller-assisted turn (velocity {_boat.VelocityXZ}, yaw {_boat.GlobalRotation.Y:F4})");
        Require(_boat.HazardFault.Stage == VoyageBoatFaultStage.Recovering &&
            Near(_boat.HazardFault.RemainingSeconds, 1f, 0.00001f), "the stall ends after two seconds");
        await VerifyReturningThrust(engine);
    }

    private async Task VerifyReturningThrust(AudioStreamPlayer3D engine)
    {
        await Drive(12, Ahead);
        Require(_boat.VelocityXZ.Length() < 0.04f && _boat.WakeInput.Throttle is > 0f and < 0.2f,
            "engine recovery starts with gently applied thrust");
        await Drive(18, Ahead);
        Require(_boat.WakeInput.Throttle is > 0.4f and < 0.55f && _boat.WakeInput.WashStrength is > 0.35f and < 0.75f
            && engine.Playing && engine.VolumeDb < -24f, "engine sound and whitewater return with partial thrust");
        await Drive(30, Astern);
        Require(_boat.HazardFault == default && _boat.WakeInput.Throttle < -0.98f,
            "recovery reaches the current reverse demand after one second");
        await Drive(180, Astern);
        Require(_boat.VelocityXZ.Y > 1.4f && _boat.WakeInput.Throttle == -1f, "the recovered launch has normal reverse thrust");
    }

    private async Task VerifyHazardSnapshot()
    {
        Place(Vector3.Zero);
        var stalled = new VoyageBoatFault(VoyageBoatFaultStage.Stalled, 0.25f);
        _boat.RestoreHazardFault(stalled);
        Require(_boat.HazardFault == stalled, "restoring a stall preserves the fractional time");
        await Drive(15, Ahead);
        var recovering = _boat.HazardFault;
        Require(recovering.Stage == VoyageBoatFaultStage.Recovering &&
            Near(recovering.RemainingSeconds, 1f, 0.00001f), "a restored stall runs only for its remaining time");
        foreach (var invalid in new VoyageBoatFault[]
        {
            new((VoyageBoatFaultStage)12, 0f), new(VoyageBoatFaultStage.Ready, 1f),
            new(VoyageBoatFaultStage.Stalled, 0f), new(VoyageBoatFaultStage.Stalled, 2.01f),
            new(VoyageBoatFaultStage.Recovering, float.PositiveInfinity), new(VoyageBoatFaultStage.Recovering, float.NaN)
        })
        {
            try { _boat.RestoreHazardFault(invalid); }
            catch (ArgumentOutOfRangeException) { continue; }
            throw new InvalidOperationException($"Accepted an invalid boat fault {invalid}.");
        }
        Require(_boat.HazardFault == recovering, "invalid snapshots leave the live state intact");
        _boat.RestoreHazardFault(new(VoyageBoatFaultStage.Recovering, 0.5f));
        await Drive(1, Ahead);
        Require(Near(_boat.WakeInput.Throttle, 0.5f, 0.00001f), "restoring a recovery restores its thrust fraction");
        _boat.RestoreHazardFault(default);
    }

    private async Task VerifyHazardImpulse()
    {
        const ulong LaunchingPulse = 2;
        var blast = Vector3.Up * 100f;
        _boat.Tie(Vector3.Zero, 0f);
        Require(!_boat.ApplyHazardImpulse(LaunchingPulse, blast, _boat.GlobalPosition, stall: true),
            "a berth holds the launch through a hazard pulse");
        _boat.Release();
        await Drive(2, Vector2.Zero);
        var contact = _boat.ToGlobal(_boat.CenterOfMass + new Vector3(0.2f, 0f, -0.35f));
        Require(_boat.ApplyHazardImpulse(LaunchingPulse, blast, contact, stall: false), "a free launch accepts the pulse");
        await Drive(2, Vector2.Zero);
        Require(_boat.LinearVelocity.Y is > 6f and <= 7.01f && _boat.AngularVelocity.Length() > 0.3f,
            $"the pulse adds at most 7 m/s upward speed and imparts torque (linear {_boat.LinearVelocity}, angular {_boat.AngularVelocity})");
        Require(_boat.ApplyHazardImpulse(3, Vector3.Right * 0.02f, _boat.GlobalPosition, stall: false)
            && !_boat.ApplyHazardImpulse(LaunchingPulse, blast, contact, stall: false), "an intervening pulse preserves event deduplication");

        float clearance = float.NegativeInfinity;
        for (int i = 0; i < 55; i++)
        {
            await Drive(1, Vector2.Zero);
            clearance = Mathf.Max(clearance, HullClearance());
        }
        GD.Print($"Hazard pulse lifted the entire hull {clearance:F2} m clear of the water.");
        Require(clearance > 0.25f, "the extreme pulse lifts the entire collision hull clear of the surface");
        await Drive(160, Vector2.Zero);
        Require(_boat.HazardFault == default && Near(_boat.GlobalPosition.Y, 0f, 0.05f),
            "after falling back the hull settles without changing the fault state");
    }

    private async Task VerifyMechanicalFault()
    {
        Place(Vector3.Zero);
        _boat.ResetHelm();
        await StepHazardHelm(new(0f, 1f), 60);
        float demand = _boat.LeverDemand;
        Require(demand > 0.5f && _boat.Telemetry.Throttle > 0.5f, "The mechanical helm supplied no test throttle.");
        _boat.RestoreHazardFault(new(VoyageBoatFaultStage.Stalled, VoyageBoatFault.StallSeconds));
        await StepHazardHelm(default, 100);
        Require(_boat.LeverDemand == demand && _boat.Engine.Mode == BoatEngineMode.Running &&
            _boat.Telemetry.Throttle == 0f && _boat.ShaftLoad == 0f && _boat.Engine.Rpm == 0f,
            "An offshore stall reset the lever or left the mechanical engine producing power.");
        await StepHazardHelm(default, 82);
        Require(_boat.HazardFault == default && _boat.LeverDemand == demand && _boat.Telemetry.Throttle > 0.5f,
            "Mechanical propulsion did not recover to the same lever demand.");
        _boat.ResetHelm();
    }

    private async Task StepHazardHelm(HelmIntent intent, int ticks)
    {
        for (int i = 0; i < ticks; ++i)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            _boat.StepHelm(1f / 60f, intent, nearby: true, pilotActive: true, holdPosition: false, walker: null);
        }
    }

    private float HullClearance()
    {
        float lowest = float.PositiveInfinity;
        foreach (var node in _boat.GetChildren())
        {
            if (node is not CollisionShape3D shape || shape.Shape is not ConvexPolygonShape3D hull) continue;
            foreach (Vector3 point in hull.Points) lowest = Mathf.Min(lowest, shape.ToGlobal(point).Y);
        }
        Require(float.IsFinite(lowest), "the collision hull has baked convex surfaces");
        return lowest;
    }
}
