using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperGaitLayerTest : WatchStartupTest
{
    private const string Forward = "survey_forward", Sprint = "survey_fast";
    private const string LookRight = "patrol_look_right", LookLeft = "patrol_look_left";
    private const float PelvisOffsetCeiling = .02f, RestOffset = .0005f, StartDrop = .001f;
    private static readonly float BodyAngleCeiling = Mathf.DegToRad(5f), HeadAngleCeiling = Mathf.DegToRad(2.5f);
    private static readonly float StartLean = Mathf.DegToRad(1f), StopLean = Mathf.DegToRad(.8f);
    private static readonly float TurnRoll = Mathf.DegToRad(.5f), SettledLean = Mathf.DegToRad(.25f);
    private static readonly float RestAngle = Mathf.DegToRad(.05f);
    private const float StopSettleSeconds = .8f, ReboundShare = .35f, SecondSwingShare = .10f;
    private const float ActiveWalkSpeed = 1f, DeepLookPitch = -.65f, NeutralAimTolerance = .05f;
    private const float DeckForce = 14f, MinimumDeckAcceleration = 2f, DeckRelativeSpeedTolerance = .08f;
    private KeeperBody _keeper;

    protected override async Task RunTest()
    {
        var floor = new StaticBody3D { Position = Vector3.Down * .5f };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(40, 1, 60) } });
        var arena = new Node3D();
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        player.Position = new(0, .035f, 20);
        arena.AddChild(floor);
        arena.AddChild(player);
        Root.AddChild(arena);
        try
        {
            player.SetControlled(true);
            _keeper = player.GetNode<KeeperBody>("Keeper");
            await Record(.65f, "settle");
            await CheckStartAndStop();
            await CheckTurns();
            await CheckSprint();
            await CheckHookLookDown(player);
            CheckRest(await Record(2.4f, "long stand"));
            await CheckMovingSupport();
        }
        finally
        {
            foreach (string action in new[] { Forward, Sprint, LookRight, LookLeft }) Input.ActionRelease(action);
            arena.QueueFree();
            await ToSignal(arena, Node.SignalName.TreeExited);
        }
        GD.Print("Keeper gait layer passed: start lean, damped stop, turn lean and head stabilisation stayed restrained.");
        Quit();
    }

    private async Task CheckStartAndStop()
    {
        Input.ActionPress(Forward);
        var start = await Record(.5f, "start");
        float lean = -start.Min(delta => delta.ChestAngles.X);
        float drop = -start.Min(delta => delta.PelvisOffset.Y);
        GD.Print($"Start: chest lean {Mathf.RadToDeg(lean):F2}°, pelvis drop {drop * 1000:F1} mm.");
        Require(lean > StartLean && drop > StartDrop, "Starting to walk did not lean the chest forward over a lowered pelvis.");
        var deepest = start.MinBy(delta => delta.ChestAngles.X);
        Require(deepest.HeadAngles.X > 0, "The head did not counter the starting lean.");
        await Record(.9f, "steady walk");
        Input.ActionRelease(Forward);
        CheckStop(await Record(1.2f, "stop"));
    }

    private static void CheckStop(KeeperLayerDelta[] stop)
    {
        var pitch = stop.Select(delta => delta.ChestAngles.X).ToArray();
        int peak = Array.IndexOf(pitch, pitch.Min());
        float forward = -pitch[peak];
        float rebound = Mathf.Max(0, pitch.Skip(peak).Max());
        int back = peak + Array.IndexOf(pitch.Skip(peak).ToArray(), pitch.Skip(peak).Max());
        float second = Mathf.Max(0, -pitch.Skip(back).Min());
        int settled = Mathf.CeilToInt(StopSettleSeconds * Engine.PhysicsTicksPerSecond);
        float tail = pitch.Skip(settled).Max(Mathf.Abs);
        GD.Print($"Stop: forward {Mathf.RadToDeg(forward):F2}°, rebound {Mathf.RadToDeg(rebound):F2}°, " +
            $"second swing {Mathf.RadToDeg(second):F3}°, residual after {StopSettleSeconds:F1} s {Mathf.RadToDeg(tail):F3}°.");
        Require(forward > StopLean, "Stopping did not pitch the chest forward.");
        Require(rebound <= ReboundShare * forward && second <= SecondSwingShare * forward,
            "The stop recovery swung more than once.");
        Require(tail < SettledLean, "The stop did not settle within the expected time.");
    }

    private async Task CheckTurns()
    {
        var right = await WalkingTurn(LookRight);
        var left = await WalkingTurn(LookLeft);
        GD.Print($"Turn roll: right pelvis {Mathf.RadToDeg(right.Pelvis):F2}° chest {Mathf.RadToDeg(right.Chest):F2}° " +
            $"head {Mathf.RadToDeg(right.Head):F2}°, left pelvis {Mathf.RadToDeg(left.Pelvis):F2}° " +
            $"chest {Mathf.RadToDeg(left.Chest):F2}° head {Mathf.RadToDeg(left.Head):F2}°.");
        Require(right.Chest < -TurnRoll && right.Pelvis < 0 && left.Chest > TurnRoll && left.Pelvis > 0,
            "Walking turns did not lean the body into the turn.");
        Require(right.Head > 0 && left.Head < 0, "The head did not counter the turning lean.");
        Require(right.ChestYaw < 0 && right.PelvisYaw > 0 && left.ChestYaw > 0 && left.PelvisYaw < 0,
            "The chest did not lead the pelvis through the turn.");
    }

    private readonly record struct TurnLean(float Pelvis, float Chest, float Head, float PelvisYaw, float ChestYaw);

    private async Task<TurnLean> WalkingTurn(string look)
    {
        Input.ActionPress(Forward);
        await Record(.9f, "walk before turn");
        Input.ActionPress(look);
        var turning = (await Record(.5f, look)).Skip(15).ToArray();
        Input.ActionRelease(look);
        Input.ActionRelease(Forward);
        await Record(1.2f, "stop after turn");
        return new(turning.Average(delta => delta.PelvisAngles.Z), turning.Average(delta => delta.ChestAngles.Z),
            turning.Average(delta => delta.HeadAngles.Z), turning.Average(delta => delta.PelvisAngles.Y),
            turning.Average(delta => delta.ChestAngles.Y));
    }

    private async Task CheckSprint()
    {
        Input.ActionPress(Forward);
        Input.ActionPress(Sprint);
        var sprint = (await Record(1.2f, "sprint")).Skip(48).ToArray();
        Input.ActionRelease(Sprint);
        Input.ActionRelease(Forward);
        float lean = -sprint.Average(delta => delta.ChestAngles.X);
        float twist = sprint.Max(delta => delta.ChestAngles.Y) - sprint.Min(delta => delta.ChestAngles.Y);
        GD.Print($"Sprint: chest lean {Mathf.RadToDeg(lean):F2}°, step twist range {Mathf.RadToDeg(twist):F2}°.");
        Require(lean > Mathf.DegToRad(.5f) && twist > Mathf.DegToRad(.5f),
            "The sprint added no forward lean or step-phased spine twist.");
        await Record(1.2f, "stop after sprint");
    }

    private async Task CheckHookLookDown(PatrolPlayer player)
    {
        SendInspection(true);
        try
        {
            await Record(.55f, "inspect hooks");
            Require(player.InspectingHooks && Mathf.Asin(-player.Lens.GlobalBasis.Z.Y) < DeepLookPitch &&
                Mathf.Abs(_keeper.Signals.Aim) < NeutralAimTolerance, "Tab did not pitch the lens from a level input aim.");
            Input.ActionPress(Forward);
            var start = await Record(.5f, "walk with the hook view down");
            Require(_keeper.Signals.SupportRelativeVelocity.Length() > ActiveWalkSpeed, "The inspected keeper did not walk.");
            Require(start.All(delta => MaxAxis(delta.ChestAngles) < RestAngle && delta.PelvisOffset.Length() < RestOffset),
                "The hook view retained trunk motion when starting to walk.");
        }
        finally
        {
            Input.ActionRelease(Forward);
            SendInspection(false);
        }
    }

    private void SendInspection(bool pressed)
    {
        using var input = new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, Pressed = pressed };
        Root.PushInput(input, true);
    }

    private async Task CheckMovingSupport()
    {
        var deck = new RigidBody3D { GravityScale = 0, CanSleep = false, LockRotation = true, Position = Vector3.Down * .5f };
        deck.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(14, 1, 30) } });
        var arena = new Node3D();
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        player.Position = Vector3.Up * .035f;
        arena.Position = Vector3.Right * 30;
        arena.AddChild(deck);
        arena.AddChild(player);
        Root.AddChild(arena);
        try
        {
            player.SetControlled(true);
            _keeper = player.GetNode<KeeperBody>("Keeper");
            await Record(.4f, "settle on the deck");
            deck.ConstantForce = Vector3.Forward * DeckForce;
            var ride = await Record(.7f, "ride the accelerating deck");
            var motion = _keeper.Signals;
            Require(player.SupportingBody == deck && motion.Acceleration.Length() > MinimumDeckAcceleration,
                $"The keeper was not riding the accelerating deck. Deck speed {deck.LinearVelocity}, keeper acceleration {motion.Acceleration}.");
            float pitch = ride.Max(delta => Mathf.Abs(delta.ChestAngles.X));
            Require(motion.SupportRelativeVelocity.Length() < DeckRelativeSpeedTolerance && pitch < RestAngle,
                $"The deck produced relative speed {motion.SupportRelativeVelocity.Length():F3} m/s and gait pitch {Mathf.RadToDeg(pitch):F2}°.");
        }
        finally
        {
            arena.QueueFree();
            await ToSignal(arena, Node.SignalName.TreeExited);
        }
    }

    private static void CheckRest(KeeperLayerDelta[] standing)
    {
        var last = standing[^1];
        float angle = new[] { last.PelvisAngles, last.ChestAngles, last.HeadAngles }.Max(angles => angles.Length());
        GD.Print($"Rest: residual angle {Mathf.RadToDeg(angle):F4}°, offset {last.PelvisOffset.Length() * 1000:F3} mm.");
        Require(angle < RestAngle && last.PelvisOffset.Length() < RestOffset, "The gait layer did not fade while standing.");
    }

    private async Task<KeeperLayerDelta[]> Record(float seconds, string phase)
    {
        var samples = new List<KeeperLayerDelta>();
        int frames = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        for (int frame = 0; frame < frames; frame++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            var delta = _keeper.LayerDelta(KeeperBodyLayerSlot.Gait);
            CheckCeilings(delta, phase);
            samples.Add(delta);
        }
        return samples.ToArray();
    }

    private static void CheckCeilings(KeeperLayerDelta delta, string phase)
    {
        bool body = MaxAxis(delta.PelvisAngles) <= BodyAngleCeiling && MaxAxis(delta.ChestAngles) <= BodyAngleCeiling;
        Require(delta.PelvisOffset.Length() <= PelvisOffsetCeiling && body &&
            delta.HeadAngles.Length() <= HeadAngleCeiling, $"The gait layer exceeded its restrained ceiling during {phase}: {delta}.");
    }

    private static float MaxAxis(Vector3 value) => Mathf.Max(Mathf.Abs(value.X), Mathf.Max(Mathf.Abs(value.Y), Mathf.Abs(value.Z)));
}
