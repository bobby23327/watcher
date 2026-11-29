using Godot;
using System;

public partial class KeeperRigReview : Node3D
{
    private enum Pose { Bind, Reach, Grip, Step }
    private const float GripRadius = .027f;
    private Skeleton3D _rig;
    private Camera3D _camera;

    public override void _Ready()
    {
        _rig = GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        _camera = GetNode<Camera3D>("Camera");
        var gray = new StandardMaterial3D { AlbedoColor = new(.55f, .57f, .58f), Roughness = .8f };
        foreach (var part in GetNode("Keeper").FindChildren("*", "MeshInstance3D", true, false))
            ((MeshInstance3D)part).MaterialOverride = gray;
        ApplyPose((int)Pose.Bind);
        View(35);
        GD.Print("1 bind, 2 reach, 3 grip, 4 step. F front, R oblique, B back.");
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Key1: ApplyPose((int)Pose.Bind); break;
            case Key.Key2: ApplyPose((int)Pose.Reach); break;
            case Key.Key3: ApplyPose((int)Pose.Grip); break;
            case Key.Key4: ApplyPose((int)Pose.Step); break;
            case Key.F: View(0); break;
            case Key.R: View(35); break;
            case Key.B: View(180); break;
        }
    }

    public void ApplyPose(int index)
    {
        _rig.ResetBonePoses();
        switch ((Pose)index)
        {
            case Pose.Bind: break;
            case Pose.Reach:
                Rotate("Chest", new(-.07f, -.14f, 0));
                Rotate("Head", new(-.08f, .30f, 0));
                PoseArm(KeeperHand.Right, new(-.03f, -.12f, -.12f), KeeperGrip.Point);
                PoseArm(KeeperHand.Left, new(-.04f, -.22f, .20f), KeeperGrip.Relaxed);
                break;
            case Pose.Grip:
                PoseArm(KeeperHand.Right, new(-.03f, -.05f, .03f), KeeperGrip.Handle);
                PoseArm(KeeperHand.Left, new(.03f, .06f, .04f), KeeperGrip.Handle);
                break;
            case Pose.Step: ApplyStep(); break;
            default: throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private void PoseArm(KeeperHand hand, Vector3 offset, KeeperGrip grip)
    {
        var solver = new KeeperArmSolver(_rig, hand);
        var wrist = _rig.GetBoneGlobalPose(KeeperBody.RequireBone(_rig, hand == KeeperHand.Left ? "HandL" : "HandR"));
        var target = wrist.TranslatedLocal(KeeperArmSolver.SocketOffset(hand, grip)).Translated(offset);
        solver.Solve(target, grip, GripRadius, 0, 1, followForearm: grip == KeeperGrip.Relaxed);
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
        float azimuth = Mathf.DegToRad(angle);
        var center = new Vector3(0, .86f, -.03f);
        var offset = new Vector3(Mathf.Sin(azimuth), angle == 35 ? .14f : 0, -Mathf.Cos(azimuth));
        _camera.LookAtFromPosition(center + offset * 3, center);
    }
}
