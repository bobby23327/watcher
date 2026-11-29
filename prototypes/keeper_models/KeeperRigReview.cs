using Godot;
using System;

public partial class KeeperRigReview : Node3D
{
    private enum Pose { Bind, Reach, Grip, Step, Equipment, Idle, Walk, Radio }
    private const float GripRadius = .027f;
    private const float RadioGripClearance = .004f, LanternGripClearance = .0036f;
    private Skeleton3D _rig;
    private Node3D _keeper;
    private MeshInstance3D _deck;
    private KeeperMotionRig _motion;
    private Camera3D _camera;
    private HeldPreview _radio, _lantern, _detail;
    private readonly KeeperHandMotion _carry = new();
    private Pose _pose;
    private float _seconds, _angle;
    private bool _paused;

    private bool Held => _pose is Pose.Equipment or Pose.Idle or Pose.Walk or Pose.Radio;
    private bool Animated => _pose is Pose.Idle or Pose.Walk or Pose.Radio;

    public override void _Ready()
    {
        _keeper = GetNode<Node3D>("Keeper");
        _rig = _keeper.GetNode<Skeleton3D>("Model/Skeleton3D");
        _motion = new(_rig);
        _deck = GetNode<MeshInstance3D>("Deck");
        ((ShaderMaterial)_deck.MaterialOverride).SetShaderParameter("step_length",
            KeeperWalkAnimation.Duration * KeeperWalkAnimation.Speed / 2);
        _camera = GetNode<Camera3D>("Camera");
        _radio = new(_rig, KeeperHand.Left, GetNode<HandheldItem>("Keeper/LeftHand/Grip/Radio"), RadioGripClearance);
        _lantern = new(_rig, KeeperHand.Right, GetNode<HandheldItem>("Keeper/RightHand/Grip/Lantern"), LanternGripClearance);
        var gray = new StandardMaterial3D { AlbedoColor = new(.55f, .57f, .58f), Roughness = .8f };
        foreach (string branch in new[] { "Keeper/Model", "Keeper/HeadMount" })
            foreach (var part in GetNode(branch).FindChildren("*", "MeshInstance3D", true, false))
                ((MeshInstance3D)part).MaterialOverride = gray;
        ApplyPose((int)Pose.Bind);
        View(35);
        GD.Print("1 bind, 2 reach, 3 grip, 4 step, 5 carry. 6 radio detail, 7 lantern detail.");
        GD.Print("8 held idle, 9 patrol walk, 0 radio call. P pause, F/R/B view. Space manual transmit in carry, Enter lamp.");
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Echo: false } key) return;
        if (_pose == Pose.Equipment && key.Keycode == Key.Space) _radio.Use(key.Pressed);
        if (Held && key.Keycode == Key.Enter) _lantern.Use(key.Pressed);
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Key1: ApplyPose((int)Pose.Bind); break;
            case Key.Key2: ApplyPose((int)Pose.Reach); break;
            case Key.Key3: ApplyPose((int)Pose.Grip); break;
            case Key.Key4: ApplyPose((int)Pose.Step); break;
            case Key.Key5: ApplyPose((int)Pose.Equipment); View(35); break;
            case Key.Key6: ShowDetail(_radio); break;
            case Key.Key7: ShowDetail(_lantern); break;
            case Key.Key8: ApplyPose((int)Pose.Idle); View(-28); break;
            case Key.Key9: ApplyPose((int)Pose.Walk); View(55); break;
            case Key.Key0: ApplyPose((int)Pose.Radio); View(-34); break;
            case Key.P when Animated: _paused = !_paused; break;
            case Key.F: View(0); break;
            case Key.R: View(35); break;
            case Key.B: View(180); break;
        }
    }

    public void ApplyPose(int index)
    {
        var pose = (Pose)index;
        if (!Enum.IsDefined(pose)) throw new ArgumentOutOfRangeException(nameof(index));
        if (_pose != pose || pose != Pose.Equipment) _radio.Use(false);
        _pose = pose;
        _paused = false;
        _seconds = 0;
        _keeper.Position = Vector3.Zero;
        _deck.Visible = Animated;
        _radio.Item.Visible = _lantern.Item.Visible = Held;
        if (!Held)
        {
            _lantern.Use(false);
            if (_detail != null) View(35);
        }
        _lantern.ResetSwing();
        _rig.ResetBonePoses();
        PoseSelection();
        if (_detail == null) FrameView();
    }

    private void PoseSelection()
    {
        switch (_pose)
        {
            case Pose.Bind: break;
            case Pose.Reach: ApplyReach(); break;
            case Pose.Grip:
                PoseArm(KeeperHand.Right, new(-.03f, -.05f, .03f), KeeperGrip.Handle);
                PoseArm(KeeperHand.Left, new(.03f, .06f, .04f), KeeperGrip.Handle);
                break;
            case Pose.Step: ApplyStep(); break;
            case Pose.Equipment: PresentCarry(0); break;
            case Pose.Idle or Pose.Walk or Pose.Radio: PresentMotion(0); break;
        }
    }

    public override void _Process(double delta)
    {
        if (!Held)
        {
            _radio.Item.AdvanceDocked((float)delta);
            return;
        }
        if (!Animated) PresentCarry((float)delta);
        else if (!_paused) PresentMotion((float)delta);
        if (_detail != null) FrameDetail(_detail);
        else if (_pose == Pose.Walk) FrameView();
    }

    private void PresentCarry(float delta)
    {
        _radio.Present(_carry.Carry(KeeperHand.Left, _radio.Item), delta);
        _lantern.Present(_carry.Carry(KeeperHand.Right, _lantern.Item), delta);
    }

    private void PresentMotion(float delta)
    {
        float duration = _pose switch
        {
            Pose.Idle => KeeperIdleAnimation.Duration,
            Pose.Walk => KeeperWalkAnimation.Duration,
            Pose.Radio => KeeperRadioAnimation.Duration,
            _ => throw new InvalidOperationException($"No animation for {_pose}."),
        };
        _seconds = Mathf.PosMod(_seconds + delta, duration);
        // The deck is patterned at half-stride intervals, so the walk can loop with a tracking camera.
        if (_pose == Pose.Walk) _keeper.Position = Vector3.Forward * (KeeperWalkAnimation.Speed * _seconds);
        var radio = _carry.Carry(KeeperHand.Left, _radio.Item);
        var lantern = _carry.Carry(KeeperHand.Right, _lantern.Item);
        var frame = _pose switch
        {
            Pose.Idle => KeeperIdleAnimation.Sample(_seconds, radio, lantern),
            Pose.Walk => KeeperWalkAnimation.Sample(_seconds, radio, lantern),
            Pose.Radio => KeeperRadioAnimation.Sample(_seconds, radio, lantern),
            _ => throw new InvalidOperationException($"No animation for {_pose}."),
        };
        _motion.Apply(frame);
        _radio.Use(frame.Transmit);
        _radio.Present(frame.RadioPalm, delta);
        _lantern.Present(frame.LanternPalm, delta, swinging: true);
    }

    private void ShowDetail(HeldPreview item)
    {
        if (!Held) ApplyPose((int)Pose.Equipment);
        _detail = item;
        FrameDetail(item);
    }

    private void FrameDetail(HeldPreview held)
    {
        var item = held.Item.GlobalTransform;
        bool radio = held == _radio;
        var center = item * (held.Grip.Origin + (radio ? new Vector3(.021f, .021f, 0) : new Vector3(0, -.039f, 0)));
        var direction = radio ? new Vector3(-.82f, .30f, .56f) : new Vector3(.66f, .39f, -.86f);
        _camera.Size = radio ? .245f : .28f;
        _camera.LookAtFromPosition(center + item.Basis * direction * .48f, center);
    }

    private void PoseArm(KeeperHand hand, Vector3 offset, KeeperGrip grip)
    {
        var solver = new KeeperArmSolver(_rig, hand);
        var wrist = _rig.GetBoneGlobalPose(KeeperBody.RequireBone(_rig, hand == KeeperHand.Left ? "HandL" : "HandR"));
        var target = wrist.TranslatedLocal(KeeperArmSolver.SocketOffset(hand, grip)).Translated(offset);
        solver.Solve(target, grip, GripRadius, 0, 1, followForearm: grip == KeeperGrip.Relaxed);
    }

    private void ApplyReach()
    {
        Rotate("Chest", new(-.07f, -.14f, 0));
        Rotate("Head", new(-.08f, .30f, 0));
        PoseArm(KeeperHand.Right, new(-.03f, -.12f, -.12f), KeeperGrip.Point);
        PoseArm(KeeperHand.Left, new(-.04f, -.22f, .20f), KeeperGrip.Relaxed);
    }

    private void ApplyStep()
    {
        const float drop = .105f;
        int pelvis = KeeperBody.RequireBone(_rig, "Pelvis");
        _rig.SetBonePosePosition(pelvis, _rig.GetBoneRest(pelvis).Origin + Vector3.Down * drop);
        Rotate("Chest", new(-.13f, .12f, 0));
        Rotate("Head", new(.11f, -.28f, 0));
        new KeeperLimb(_rig, KeeperHand.Left).Step(drop, new(0, 0, -.14f), 0, 1);
        new KeeperLimb(_rig, KeeperHand.Right).Step(drop, new(0, .09f, .15f), .24f, 1);
        PoseArm(KeeperHand.Left, new(-.05f, -.24f, .14f), KeeperGrip.Relaxed);
        PoseArm(KeeperHand.Right, new(.03f, -.16f, .12f), KeeperGrip.Relaxed);
    }

    private void Rotate(string bone, Vector3 euler) =>
        _rig.SetBonePoseRotation(KeeperBody.RequireBone(_rig, bone), Quaternion.FromEuler(euler));

    private void View(float angle)
    {
        _detail = null;
        _angle = angle;
        FrameView();
    }

    private void FrameView()
    {
        _camera.Size = 1.96f;
        float azimuth = Mathf.DegToRad(_angle);
        var center = _keeper.Position + new Vector3(0, .86f, -.03f);
        float elevation = Animated ? .12f : _angle == 35 ? .14f : 0;
        var offset = new Vector3(Mathf.Sin(azimuth), elevation, -Mathf.Cos(azimuth));
        _camera.LookAtFromPosition(center + offset * 3, center);
    }

    private sealed class HeldPreview
    {
        public readonly HandheldItem Item;
        public Transform3D Grip => Item.Grip(_hand);
        private readonly Skeleton3D _rig;
        private readonly KeeperHand _hand;
        private readonly KeeperArmSolver _arm;
        private readonly Node3D _socket;
        private readonly float _gripClearance;
        private Vector3 _lastPalm, _velocity, _acceleration;

        public HeldPreview(Skeleton3D rig, KeeperHand hand, HandheldItem item, float gripClearance)
        {
            Item = item;
            _rig = rig;
            _hand = hand;
            _arm = new(rig, hand);
            _gripClearance = gripClearance;
            _socket = item.GetParent<Node3D>();
            Item.Prepare(hand);
            ResetSwing();
        }

        public void Use(bool pressed) => Item.Use(pressed, _hand);

        public void ResetSwing()
        {
            Item.Dress(Grip.AffineInverse(), false);
            _velocity = _acceleration = Vector3.Zero;
        }

        public void Present(Transform3D palm, float delta, bool swinging = false)
        {
            if (delta > 0) palm = AdvanceItem(palm, delta, swinging);
            _lastPalm = palm.Origin;
            var profile = Item.Profile;
            bool hasUsePoint = Item.TryGetUsePoint(_hand, out var pad);
            // The radio key springs back as soon as Use(false) releases its operating hand.
            float press = hasUsePoint && Item.IsUsing ? Item.ThumbPress : 0;
            _arm.Solve(palm, profile.Grip, profile.GripRadius + _gripClearance, press, 1,
                hasUsePoint ? pad : null);
            _socket.Position = _arm.GripOffset;
        }

        private Transform3D AdvanceItem(Transform3D palm, float delta, bool swinging)
        {
            var basis = swinging ? _rig.GlobalBasis * palm.Basis : _socket.GlobalBasis;
            var acceleration = swinging ? TrackAcceleration(palm.Origin, delta) : Vector3.Zero;
            Item.Advance(basis.Orthonormalized(), acceleration, Vector3.Zero, 1, delta);
            if (!swinging) return palm;
            // The existing lantern has an integral bail, so the wrist follows its swing as a unit.
            var grip = Grip;
            palm.Basis *= (Item.Transform * grip).Basis;
            Item.Transform = grip.AffineInverse();
            return palm;
        }

        private Vector3 TrackAcceleration(Vector3 palm, float delta)
        {
            const float Response = 12f, MaxAcceleration = 2.25f;
            var velocity = (palm - _lastPalm) / delta;
            var acceleration = ((velocity - _velocity) / delta).LimitLength(MaxAcceleration);
            _velocity = velocity;
            _acceleration = _acceleration.Lerp(acceleration, 1 - Mathf.Exp(-Response * delta));
            return _rig.GlobalBasis * _acceleration;
        }
    }
}
