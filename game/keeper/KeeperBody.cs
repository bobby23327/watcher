using Godot;
using System;
using Move = PatrolPlayer.Movement;

public partial class KeeperBody : Node3D
{
    private const int HeadLayer = 18;
    private const float PoseResponse = 15f, SwimCadence = 3.4f, BreathCadence = 1.47f;
    private Skeleton3D _rig;
    private KeeperHands _hands;
    private ShapeCast3D _clearance;
    private KeeperLimb _left, _right;
    private PatrolPlayer _player;
    private int _pelvis, _chest, _head;
    private bool _leftPlanted;
    private float _breath, _stroke, _amplitude, _carry = 1;
    private float _stride, _swing, _drop, _aim, _blend, _breathing;
    private float _followYaw, _turnLag, _inertia;
    private Vector3 _travel;

    public override void _EnterTree()
    {
        _player = GetParent<PatrolPlayer>();
        _player.StrideTaken += Plant;
    }

    public override void _Ready()
    {
        _rig = GetNode<Skeleton3D>("Model/Skeleton3D");
        _hands = GetNode<KeeperHands>("Hands");
        _clearance = GetNode<ShapeCast3D>("HandClearance");
        _clearance.CollisionMask = _player.CollisionMask;
        _clearance.AddException(_player);
        (_pelvis, _chest, _head) = (RequireBone(_rig,"Pelvis"), RequireBone(_rig,"Chest"), RequireBone(_rig,"Head"));
        _left = new(_rig, KeeperHand.Left);
        _right = new(_rig, KeeperHand.Right);
        _rig.GetNode<MeshInstance3D>("SouWester").Layers = 1u << (HeadLayer - 1);
        GetNode<Camera3D>("../Lens").SetCullMaskValue(HeadLayer, false);
    }

    internal static int RequireBone(Skeleton3D rig, string name)
    {
        int index = rig.FindBone(name);
        return index >= 0 ? index : throw new InvalidOperationException($"Keeper rig is missing {name}.");
    }

    public override void _ExitTree() => _player.StrideTaken -= Plant;
    private void Plant(AudibleStride step) => _leftPlanted = step.Stride.Left;

    public override void _PhysicsProcess(double delta)
    {
        _clearance.Enabled = !_player.Piloting && _player.CurrentMedium == SurveyWalker.Medium.Land;
        _clearance.Position = Vector3.Up * (_player.PostureHeight - .29f);
    }

    public override void _Process(double elapsed)
    {
        float delta = (float)elapsed;
        _blend = 1 - Mathf.Exp(-PoseResponse * delta);
        _breath = Mathf.PosMod(_breath + delta * BreathCadence, Mathf.Tau);
        _breathing = Mathf.Sin(_breath);
        SampleTravel(delta);
        bool stow = _player.Piloting || _player.CurrentMovement is Move.Climbing or Move.Swimming ||
            _player.Observation > .01f || _player.PushingDoor;
        _carry = Mathf.MoveToward(_carry, stow ? 0 : 1, delta * 4.5f);
        _hands.Stow(_carry < .5f);
        PoseTrunk();
        PoseSide(_left, KeeperHand.Left, -1);
        PoseSide(_right, KeeperHand.Right, 1);
        _hands.Advance(.13f * _swing + .055f * _amplitude * Mathf.Sin(_stride * 2) + _inertia, delta);
    }

    private void SampleTravel(float delta)
    {
        float previousForward = _travel.Z;
        _travel = _player.GlobalBasis.Orthonormalized().Transposed() * _player.Velocity;
        float yaw = _player.VoyageYaw;
        _turnLag = Mathf.Clamp(Mathf.AngleDifference(yaw, _followYaw), -.20f, .20f) * Mathf.Exp(-9f * delta);
        _followYaw = yaw + _turnLag;
        float acceleration = (_travel.Z - previousForward) / Mathf.Max(delta, .001f);
        _inertia = Mathf.Lerp(_inertia, Mathf.Clamp(.02f * acceleration + _turnLag, -.22f, .22f), _blend);
        var localSpeed = new Vector2(_travel.X, _travel.Z).Length();
        bool grounded = !_player.Piloting && _player.CurrentMovement is Move.Walking or Move.Sprinting or Move.Crouching;
        float pace = grounded ? Mathf.Clamp(localSpeed / _player.WalkingSpeed, 0, 1.55f) : 0;
        _amplitude = Mathf.Lerp(_amplitude, pace, _blend);
        _stride = (_player.FootPhase + (_leftPlanted ? 0 : 1)) * Mathf.Pi;
        _swing = -Mathf.Cos(_stride) * _amplitude;
        if (_player.CurrentMovement == Move.Climbing)
            _stroke = _player.ClimbPhase;
        else
            _stroke = Mathf.PosMod(_stroke + delta * SwimCadence * (.55f + .45f * localSpeed), Mathf.Tau);
        _drop = SurveyWalker.EyeHeight - _player.PostureHeight;
        _aim = Mathf.Clamp(_player.VoyagePitch, -.72f, .85f);
    }

    private void PoseTrunk()
    {
        var pelvis = _rig.GetBoneRest(_pelvis).Origin + new Vector3(.009f*_swing, -_drop, .036f*_drop);
        _rig.SetBonePosePosition(_pelvis, pelvis);
        _rig.SetBonePoseRotation(_pelvis, Quaternion.FromEuler(new(0, -.047f*_swing, .014f*_swing)));
        var bend = .014f*_breathing - .15f*_drop - .027f*_amplitude + .15f * Mathf.Max(0, -_aim);
        _rig.SetBonePoseRotation(_chest, Quaternion.FromEuler(new(bend, .094f*_swing, -.026f*_swing)));
        _rig.SetBonePoseRotation(_head, Quaternion.FromEuler(new(_aim*.65f, 0, 0)));
    }

    private void PoseSide(KeeperLimb limb, KeeperHand hand, float side)
    {
        float swing = side * _swing;
        float lift = Mathf.Max(0, side * Mathf.Sin(_stride)) * _amplitude;
        float stroke = side * Mathf.Sin(_stroke);
        var direction = new Vector3(_travel.X, 0, _travel.Z).Normalized();
        var ankle = direction * (.245f * swing) + Vector3.Up * (.085f * lift);
        ankle.Z -= .048f + .055f * side;
        if (_player.Piloting) ankle = new(0, .13f, -.28f);
        else if (_player.CurrentMovement == Move.Climbing) ankle = new(0, .14f + .11f*stroke, -.12f);
        else if (_player.CurrentMovement == Move.Swimming) ankle = new(0, .19f + .08f*stroke, .19f+.09f*stroke);
        else if (_player.CurrentMovement == Move.Airborne) ankle = new(0, .06f + .025f*side, -.035f*side);
        limb.Step(_drop, ankle, .085f * swing, _blend);
        Arms(limb, side, swing, stroke);
        limb.Fingers(_hands.Extension(hand), _blend);
    }

    private void Arms(KeeperLimb limb, float side, float swing, float stroke)
    {
        float dip = Mathf.Sin(_carry * Mathf.Pi);
        float tuck = _clearance.Enabled && _clearance.IsColliding()
            ? 1 - Mathf.SmoothStep(.35f, 1f, _clearance.GetClosestCollisionSafeFraction()) : 0;
        var arm = new Vector3(.28f + .15f*side + .39f*_aim - .13f*swing + .014f*_breathing,
            .035f*swing - .10f*side + _turnLag, side*.022f*_amplitude);
        arm.X -= 1.40f * tuck;
        var fore = new Vector3(.09f + .065f*side - .08f*swing, 0, 0);
        var wrist = new Vector3(-.13f - .16f*_aim + .048f*swing, -.09f*side, .055f*side);
        var free = new Vector3(-.32f, side*.12f, 0);
        var reach = new Vector3(.11f, 0, 0);
        if (_player.Piloting) { free = new(.49f, -side*.23f, 0); reach.X = -.32f; }
        else if (_player.PushingDoor && side < 0) { free = new(.83f,.14f,0); reach.X = -.48f; }
        else if (_player.CurrentMovement == Move.Climbing) { free = new(.77f+.68f*stroke, -side*.15f, 0); reach.X = -.18f-.44f*stroke; }
        else if (_player.CurrentMovement == Move.Swimming) { free = new(.24f+.42f*stroke, side*(.32f+.30f*stroke), 0); reach.X = -.35f+.30f*stroke; }
        limb.Reach(free.Lerp(arm,_carry) - Vector3.Right * (.58f*dip), reach.Lerp(fore,_carry), wrist*_carry, _blend);
    }
}
