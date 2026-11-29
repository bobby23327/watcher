using Godot;
using System;

public partial class KeeperRigReview : Node3D
{
    private enum Pose { Bind, Reach, Grip, Step, Equipment }
    private const float GripRadius = .027f;
    private const float RadioGripClearance = .004f, LanternGripClearance = .0036f;
    private Skeleton3D _rig;
    private Camera3D _camera;
    private HeldPreview _radio, _lantern, _detail;
    private readonly KeeperHandMotion _carry = new();
    private Pose _pose;

    public override void _Ready()
    {
        _rig = GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        _camera = GetNode<Camera3D>("Camera");
        _radio = new(_rig, KeeperHand.Left, GetNode<HandheldItem>("Keeper/LeftHand/Grip/Radio"), RadioGripClearance);
        _lantern = new(_rig, KeeperHand.Right, GetNode<HandheldItem>("Keeper/RightHand/Grip/Lantern"), LanternGripClearance);
        var gray = new StandardMaterial3D { AlbedoColor = new(.55f, .57f, .58f), Roughness = .8f };
        foreach (string branch in new[] { "Keeper/Model", "Keeper/HeadMount" })
            foreach (var part in GetNode(branch).FindChildren("*", "MeshInstance3D", true, false))
                ((MeshInstance3D)part).MaterialOverride = gray;
        ApplyPose((int)Pose.Bind);
        View(35);
        GD.Print("1 bind, 2 reach, 3 grip, 4 step, 5 carry, 6 radio, 7 lantern. F/R/B full view. Space transmit, Enter lamp.");
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Echo: false } key) return;
        if (_pose == Pose.Equipment && key.Keycode == Key.Space) _radio.Use(key.Pressed);
        if (_pose == Pose.Equipment && key.Keycode == Key.Enter) _lantern.Use(key.Pressed);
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
            case Key.F: View(0); break;
            case Key.R: View(35); break;
            case Key.B: View(180); break;
        }
    }

    public void ApplyPose(int index)
    {
        var pose = (Pose)index;
        if (!Enum.IsDefined(pose)) throw new ArgumentOutOfRangeException(nameof(index));
        _pose = pose;
        bool carrying = pose == Pose.Equipment;
        _radio.Item.Visible = _lantern.Item.Visible = carrying;
        if (!carrying)
        {
            _radio.Use(false);
            _lantern.Use(false);
            if (_detail != null) View(35);
        }
        _rig.ResetBonePoses();
        switch (pose)
        {
            case Pose.Bind: break;
            case Pose.Reach: ApplyReach(); break;
            case Pose.Grip:
                PoseArm(KeeperHand.Right, new(-.03f, -.05f, .03f), KeeperGrip.Handle);
                PoseArm(KeeperHand.Left, new(.03f, .06f, .04f), KeeperGrip.Handle);
                break;
            case Pose.Step: ApplyStep(); break;
            case Pose.Equipment: PresentEquipment(0); break;
        }
    }

    public override void _Process(double delta)
    {
        if (_pose != Pose.Equipment)
        {
            _radio.Item.AdvanceDocked((float)delta);
            return;
        }
        PresentEquipment((float)delta);
        if (_detail != null) FrameDetail(_detail);
    }

    private void PresentEquipment(float delta)
    {
        _radio.Present(_carry, delta);
        _lantern.Present(_carry, delta);
    }

    private void ShowDetail(HeldPreview item)
    {
        if (_pose != Pose.Equipment) ApplyPose((int)Pose.Equipment);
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
        _camera.Size = 1.96f;
        float azimuth = Mathf.DegToRad(angle);
        var center = new Vector3(0, .86f, -.03f);
        var offset = new Vector3(Mathf.Sin(azimuth), angle == 35 ? .14f : 0, -Mathf.Cos(azimuth));
        _camera.LookAtFromPosition(center + offset * 3, center);
    }

    private sealed class HeldPreview
    {
        public readonly HandheldItem Item;
        public Transform3D Grip => Item.Grip(_hand);
        private readonly KeeperHand _hand;
        private readonly KeeperArmSolver _arm;
        private readonly Node3D _socket;
        private readonly float _gripClearance;

        public HeldPreview(Skeleton3D rig, KeeperHand hand, HandheldItem item, float gripClearance)
        {
            Item = item;
            _hand = hand;
            _arm = new(rig, hand);
            _gripClearance = gripClearance;
            _socket = item.GetParent<Node3D>();
            Item.Prepare(hand);
            Item.Dress(Grip.AffineInverse(), false);
        }

        public void Use(bool pressed) => Item.Use(pressed, _hand);

        public void Present(KeeperHandMotion motion, float delta)
        {
            if (delta > 0) Item.Advance(_socket.GlobalBasis.Orthonormalized(), Vector3.Zero, Vector3.Zero, 1, delta);
            var profile = Item.Profile;
            bool hasUsePoint = Item.TryGetUsePoint(_hand, out var pad);
            // The radio key springs back as soon as Use(false) releases its operating hand.
            float press = hasUsePoint && Item.IsUsing ? Item.ThumbPress : 0;
            _arm.Solve(motion.Carry(_hand, Item), profile.Grip, profile.GripRadius + _gripClearance, press, 1,
                hasUsePoint ? pad : null);
            _socket.Position = _arm.GripOffset;
        }
    }
}
