using Godot;
using System;

internal sealed class KeeperRagdoll
{
    private readonly PatrolPlayer _player;
    private KeeperBody _keeper;
    private Skeleton3D _rig;
    private KeeperArmModifier _arms;
    private PhysicalBoneSimulator3D _simulation;
    private KeeperRagdollView _view;
    private Transform3D[] _bonePoses;
    private AnimationState _animation;
    private CameraState _camera;

    private readonly record struct AnimationState(bool Process, bool PhysicsProcess, bool Arms,
        bool TopLevel, Transform3D Transform);
    private readonly record struct CameraState(bool TopLevel, Node.PhysicsInterpolationModeEnum Interpolation);

    internal KeeperRagdoll(PatrolPlayer player) => _player = player ?? throw new ArgumentNullException(nameof(player));

    internal bool Active => _simulation != null;

    internal void Begin(Transform3D eye, Vector3 velocity)
    {
        if (Active) throw new InvalidOperationException("The keeper is already a ragdoll.");
        _keeper = _player.GetNode<KeeperBody>("Keeper");
        _rig = _keeper.GetNode<Skeleton3D>("Model/Skeleton3D");
        _arms = _rig.GetNode<KeeperArmModifier>("HandIK");
        FreezeAnimation();

        _simulation = new() { Name = "Ragdoll", Active = false };
        _rig.AddChild(_simulation);
        var (pelvis, head) = KeeperRagdollRig.AddBones(_rig, _simulation, _player.CollisionMask);
        _simulation.PhysicalBonesAddCollisionException(_player.GetRid());
        _simulation.Active = true;
        _simulation.PhysicalBonesStartSimulation();
        StartFall(pelvis, velocity);

        var lens = _player.Lens;
        _camera = new(lens.TopLevel, lens.PhysicsInterpolationMode);
        lens.TopLevel = true;
        lens.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.On;
        _view = new(lens, eye, head, _player.CollisionMask);
        lens.ResetPhysicsInterpolation();
        lens.MakeCurrent();
    }

    internal void Present(float dt, bool reducedMotion)
    {
        if (!Active) throw new InvalidOperationException("The keeper is not a ragdoll.");
        _view.Present(dt, reducedMotion);
    }

    internal void Shift(Vector3 displacement)
    {
        if (!Active) return;
        _keeper.GlobalPosition += displacement;
        for (int i = 0, count = _simulation.GetChildCount(); i < count; i++)
        {
            var bone = _simulation.GetChild<PhysicalBone3D>(i);
            bone.GlobalPosition += displacement;
            bone.ForceUpdateTransform();
        }
        _keeper.ResetPhysicsInterpolation();
        _view.Shift(displacement);
    }

    internal void End()
    {
        if (!Active) return;
        if (GodotObject.IsInstanceValid(_simulation)) ReleaseSimulation();
        _simulation = null;
        _view.Dispose();
        _view = null;
        if (GodotObject.IsInstanceValid(_keeper)) RestoreAnimation();
        (_keeper, _rig, _arms, _bonePoses) = (null, null, null, null);

        var lens = _player.Lens;
        if (!GodotObject.IsInstanceValid(lens)) return;
        lens.TopLevel = _camera.TopLevel;
        lens.PhysicsInterpolationMode = _camera.Interpolation;
        lens.ResetPhysicsInterpolation();
    }

    private void FreezeAnimation()
    {
        var pose = _keeper.GetGlobalTransformInterpolated();
        _animation = new(_keeper.IsProcessing(), _keeper.IsPhysicsProcessing(), _arms.Active,
            _keeper.TopLevel, _keeper.Transform);
        _bonePoses = new Transform3D[_rig.GetBoneCount()];
        for (int i = 0; i < _bonePoses.Length; i++) _bonePoses[i] = _rig.GetBonePose(i);

        // The rendered hand IK is temporary. Bake its last targets into the starting physics pose.
        if (_animation.Arms) _arms._ProcessModificationWithDelta(0d);
        _arms.Active = false;
        _keeper.SetProcess(false);
        _keeper.SetPhysicsProcess(false);
        _keeper.TopLevel = true;
        _keeper.GlobalTransform = pose;
        _keeper.ResetPhysicsInterpolation();
    }

    private void StartFall(PhysicalBone3D pelvis, Vector3 velocity)
    {
        const float MaximumEntrySpeed = 3.2f, ForwardDrift = .28f;
        var body = _keeper.GlobalBasis.Orthonormalized();
        var turn = body * new Vector3(-.52f, 0f, .68f);
        var travel = velocity.LimitLength(MaximumEntrySpeed) - body.Z * ForwardDrift;
        for (int i = 0, count = _simulation.GetChildCount(); i < count; i++)
        {
            var bone = _simulation.GetChild<PhysicalBone3D>(i);
            bone.LinearVelocity = travel + turn.Cross(bone.GlobalPosition - pelvis.GlobalPosition);
            bone.AngularVelocity = turn;
            bone.ResetPhysicsInterpolation();
        }
    }

    private void ReleaseSimulation()
    {
        if (_simulation.IsInsideTree())
        {
            _simulation.Active = false;
            _simulation.PhysicalBonesStopSimulation();
            _rig.RemoveChild(_simulation);
        }
        _simulation.QueueFree();
    }

    private void RestoreAnimation()
    {
        for (int i = 0; i < _bonePoses.Length; i++) _rig.SetBonePose(i, _bonePoses[i]);
        _arms.Active = _animation.Arms;
        _keeper.TopLevel = _animation.TopLevel;
        _keeper.Transform = _animation.Transform;
        _keeper.SetProcess(_animation.Process);
        _keeper.SetPhysicsProcess(_animation.PhysicsProcess);
        _keeper.ResetPhysicsInterpolation();
    }
}
