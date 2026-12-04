using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperRagdollTest : AsyncSceneTest
{
    private const int MaxBodies = 13;
    private const float FloorThickness = 1f, SpawnClearance = .035f;
    private const float EarlyFallSeconds = .72f, ContactSeconds = 1.4f;
    private const float MinimumEyeDrop = .15f, MaximumEyeDrop = 1.6f;
    private const float MaximumAnchorLag = .24f;
    private const float LowestHeadContact = .09f, HighestHeadContact = .50f;
    private const float WalkingEyeLead = .08f;
    private static readonly Vector3 Shift = new(-126f, 0f, 31f);
    private PatrolPlayer _player;
    private KeeperBody _keeper;
    private Skeleton3D _rig;
    private StaticBody3D _floor;

    protected override async Task RunTest()
    {
        var arena = MakeArena();
        Root.AddChild(arena);
        _keeper = _player.GetNode<KeeperBody>("Keeper");
        _rig = _keeper.GetNode<Skeleton3D>("Model/Skeleton3D");
        try
        {
            await Place(Vector3.Zero);
            await CheckFallAndShift();
            await Place(Shift);
            await CheckReducedMotion();
        }
        finally { arena.QueueFree(); }
        GD.Print("Keeper ragdoll passed head contact, visible pose, restrained camera fall, rebase, teardown and reduced motion.");
        Quit();
    }

    private async Task CheckFallAndShift()
    {
        var start = _player.Lens.GlobalTransform;
        var simulation = Begin();
        var head = simulation.GetNode<PhysicalBone3D>("Head");
        await Present(EarlyFallSeconds, reducedMotion: false);
        CheckLensDrop(start);
        CheckControlRefresh();
        await CheckContactPose(head);

        var oldHead = head.GlobalPosition;
        var oldEye = _player.Lens.GlobalPosition;
        _floor.GlobalPosition += Shift;
        _player.ShiftVoyageFrame(Shift);
        Require(head.GlobalPosition.IsEqualApprox(oldHead + Shift) &&
            _player.Lens.GlobalPosition.IsEqualApprox(oldEye + Shift), "Voyage rebase left the head or lens in its old frame.");
        await Present(.2f, reducedMotion: false);
        CheckHeadContact(head);
        await End(simulation);
    }

    private async Task CheckContactPose(PhysicalBone3D head)
    {
        float error = float.PositiveInfinity;
        void Observe()
        {
            var rendered = _rig.GlobalTransform * _rig.GetBoneGlobalPose(head.GetBoneId()) * head.BodyOffset;
            error = rendered.Origin.DistanceTo(head.GlobalPosition);
        }
        _rig.SkeletonUpdated += Observe;
        try { await Present(ContactSeconds, reducedMotion: false); }
        finally { _rig.SkeletonUpdated -= Observe; }
        CheckHeadContact(head);
        Require(error < .05f, $"The skinned head diverged from its physical bone by {error:F3} m.");
    }

    private async Task CheckReducedMotion()
    {
        _player.Lens.GlobalPosition += Vector3.Forward * WalkingEyeLead;
        var start = _player.Lens.GlobalTransform;
        var simulation = Begin();
        var head = simulation.GetNode<PhysicalBone3D>("Head");
        var eyeInHead = head.GlobalTransform.AffineInverse() * start.Origin;
        CheckControlRefresh();
        await Present(EarlyFallSeconds + ContactSeconds, reducedMotion: true);
        Require(start.Basis.IsEqualApprox(_player.Lens.GlobalBasis), "Reduced motion tilted the defeat camera.");
        Require(start.Origin.Y - _player.Lens.GlobalPosition.Y >= MinimumEyeDrop &&
            _player.Lens.GlobalPosition.DistanceTo(head.GlobalTransform * eyeInHead) < MaximumAnchorLag,
            "The stabilized defeat camera stopped following the physical head.");
        CheckHeadContact(head);
        await End(simulation);
    }

    private void CheckControlRefresh()
    {
        var eye = _player.Lens.GlobalTransform;
        _player.SetControlled(false);
        Require(eye.IsEqualApprox(_player.Lens.GlobalTransform), "Refreshing disabled patrol controls moved the defeat camera.");
    }

    private PhysicalBoneSimulator3D Begin()
    {
        var eye = _player.Lens.GlobalTransform;
        var speed = _player.Velocity;
        _player.SetControlled(false);
        _player.DefeatRagdoll.Begin(eye, speed);
        var simulation = _rig.GetNode<PhysicalBoneSimulator3D>("Ragdoll");
        Require(simulation.GetChildCount() == MaxBodies && simulation.IsSimulatingPhysics() &&
            !_keeper.IsProcessing() && !_keeper.IsPhysicsProcessing(), "Defeat did not replace live animation with bounded body physics.");
        Require(eye.IsEqualApprox(_player.Lens.GlobalTransform), "Defeat started with a camera cut.");
        return simulation;
    }

    private async Task End(PhysicalBoneSimulator3D simulation)
    {
        _player.DefeatRagdoll.End();
        Require(!_player.DefeatRagdoll.Active && !simulation.IsInsideTree() &&
            _keeper.IsProcessing() && _keeper.IsPhysicsProcessing() && _rig.GetNode<KeeperArmModifier>("HandIK").Active,
            "Ending defeat retained rigid physics or left procedural animation disabled.");
        await ToSignal(this, SignalName.ProcessFrame);
        Require(!GodotObject.IsInstanceValid(simulation), "The detached simulation was never freed.");
    }

    private void CheckLensDrop(Transform3D start)
    {
        float drop = start.Origin.Y - _player.Lens.GlobalPosition.Y;
        float tilt = start.Basis.GetRotationQuaternion().AngleTo(_player.Lens.GlobalBasis.GetRotationQuaternion());
        Require(drop is >= MinimumEyeDrop and <= MaximumEyeDrop, $"Defeat camera dropped {drop:F3} m by {EarlyFallSeconds:F2} s.");
        Require(tilt >= Mathf.DegToRad(1f) && tilt <= Mathf.DegToRad(12f), $"Defeat camera tilted {Mathf.RadToDeg(tilt):F2}°.");
        GD.Print($"Keeper defeat camera at {EarlyFallSeconds:F2} s dropped {drop:F3} m and tilted {Mathf.RadToDeg(tilt):F2}°.");
    }

    private void CheckHeadContact(PhysicalBone3D head)
    {
        float height = head.GlobalPosition.Y - (_floor.GlobalPosition.Y + FloorThickness * .5f);
        Require(height is >= LowestHeadContact and <= HighestHeadContact && head.IsSimulatingPhysics(),
            $"The physical head did not settle against the floor. Height {height:F3} m.");
    }

    private async Task Place(Vector3 center)
    {
        _player.PlaceVoyager(center + Vector3.Up * SpawnClearance, 0f, 0f, Vector3.Zero);
        _player.SetControlled(true);
        int frames = Engine.PhysicsTicksPerSecond / 2;
        for (int i = 0; i < frames; i++) await ToSignal(this, SignalName.PhysicsFrame);
        Require(_player.IsOnFloor(), "The patrol fixture did not settle on its floor.");
    }

    private async Task Present(float seconds, bool reducedMotion)
    {
        int frames = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        for (int i = 0; i < frames; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            _player.DefeatRagdoll.Present(1f / Engine.PhysicsTicksPerSecond, reducedMotion);
        }
    }

    private Node3D MakeArena()
    {
        var arena = new Node3D();
        _floor = new() { Position = Vector3.Down * (FloorThickness * .5f) };
        _floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(24f, FloorThickness, 24f) } });
        arena.AddChild(_floor);
        _player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        arena.AddChild(_player);
        return arena;
    }

    private static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
