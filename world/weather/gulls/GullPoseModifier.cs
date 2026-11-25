using Godot;
using System;

internal partial class GullPoseModifier : SkeletonModifier3D
{
    private const float PoseThreshold = 0.001f;
    private const float ToeCurlRadians = 0.52f, NeckBankCompensation = 0.48f, InsideWristBank = 0.18f;
    private const float WristSweepRadians = 0.31f, WristDownRadians = 0.14f;
    private const float TailBankYaw = 0.22f, TailBankPitch = 0.10f, TailFlarePitch = 0.24f;
    private const float WatchYawRadians = 1.35f, WatchPitchRadians = 0.42f, WatchTiltRadians = 0.17f;
    private const float WatchTrackingRate = 6f, NeckYawShare = 0.62f;
    private const float NeckCallPitch = 0.16f, HeadCallPitch = 0.24f, JawCallPitch = 0.25f;
    internal float Bank { private get; set; }
    internal float RailGrip { get; set; }
    internal GullTrim Input { private get; set; }
    private int _neck, _head, _jaw, _tail, _leftWrist, _rightWrist, _leftToes, _rightToes;
    private float _watchYaw, _watchPitch, _watchTilt;

    public override void _Ready()
    {
        var skeleton = GetSkeleton();
        _neck = RequireJoint(skeleton, "Neck");
        _head = RequireJoint(skeleton, "Head");
        _jaw = RequireJoint(skeleton, "Jaw");
        _tail = RequireJoint(skeleton, "Tail");
        _leftWrist = RequireJoint(skeleton, "HandWing_L");
        _rightWrist = RequireJoint(skeleton, "HandWing_R");
        _leftToes = RequireJoint(skeleton, "Toes_L");
        _rightToes = RequireJoint(skeleton, "Toes_R");
    }

    private static int RequireJoint(Skeleton3D skeleton, StringName name)
    {
        int index = skeleton.FindBone(name);
        return index >= 0 ? index : throw new InvalidOperationException($"Missing gull joint {name}.");
    }

    public override void _ProcessModificationWithDelta(double delta)
    {
        var skeleton = GetSkeleton();
        GripRail(skeleton);
        TrimAirframe(skeleton);
        AimHead(skeleton, (float)delta);
    }

    private void GripRail(Skeleton3D skeleton)
    {
        if (RailGrip <= PoseThreshold) return;
        var curl = new Quaternion(Vector3.Right, RailGrip * ToeCurlRadians);
        RotateJoint(skeleton, _leftToes, curl);
        RotateJoint(skeleton, _rightToes, curl);
    }

    private void TrimAirframe(Skeleton3D skeleton)
    {
        float sweep = Input.WingSweep;
        if (sweep > PoseThreshold || Mathf.Abs(Bank) > PoseThreshold)
        {
            SweepWrist(skeleton, _leftWrist, -1, sweep, Mathf.Max(Bank, 0));
            SweepWrist(skeleton, _rightWrist, 1, sweep, Mathf.Min(Bank, 0));
        }
        if (Input.Flare <= PoseThreshold && Mathf.Abs(Bank) <= PoseThreshold) return;
        float pitch = -Mathf.Abs(Bank) * TailBankPitch - Input.Flare * TailFlarePitch;
        var trim = new Quaternion(Vector3.Up, Bank * TailBankYaw) * new Quaternion(Vector3.Right, pitch);
        RotateJoint(skeleton, _tail, trim);
    }

    private static void SweepWrist(Skeleton3D skeleton, int wrist, float side, float sweep, float insideBank)
    {
        if (sweep <= PoseThreshold && Mathf.Abs(insideBank) <= PoseThreshold) return;
        float yaw = side * sweep * WristSweepRadians - insideBank * InsideWristBank;
        float drop = -side * sweep * WristDownRadians;
        RotateJoint(skeleton, wrist, new Quaternion(Vector3.Up, yaw) * new Quaternion(Vector3.Back, drop));
    }

    private void AimHead(Skeleton3D skeleton, float dt)
    {
        TrackLook(dt);
        if (Mathf.Abs(_watchYaw) <= PoseThreshold && Mathf.Abs(_watchPitch) <= PoseThreshold
            && Mathf.Abs(_watchTilt) <= PoseThreshold && Mathf.Abs(Bank) <= PoseThreshold && Input.Call <= PoseThreshold) return;
        float pitch = -_watchPitch - Input.Call * NeckCallPitch;
        var aim = new Quaternion(Vector3.Up, _watchYaw * NeckYawShare) * new Quaternion(Vector3.Right, pitch);
        var neck = skeleton.GetBonePoseRotation(_neck);
        var counterBank = new Quaternion(Vector3.Back, -Bank * NeckBankCompensation);
        skeleton.SetBonePoseRotation(_neck, counterBank * neck * aim);
        var head = new Quaternion(Vector3.Up, _watchYaw * (1 - NeckYawShare))
            * new Quaternion(Vector3.Back, _watchTilt) * new Quaternion(Vector3.Right, -Input.Call * HeadCallPitch);
        RotateJoint(skeleton, _head, head);
        if (Input.Call > PoseThreshold)
            RotateJoint(skeleton, _jaw, new Quaternion(Vector3.Right, Input.Call * JawCallPitch));
    }

    private void TrackLook(float dt)
    {
        var direction = Input.LookDirection;
        float flat = new Vector2(direction.X, direction.Z).Length();
        float yaw = flat > PoseThreshold ? Mathf.Clamp(Mathf.Atan2(direction.X, direction.Z), -WatchYawRadians, WatchYawRadians) : 0;
        float pitch = Mathf.Clamp(Mathf.Atan2(direction.Y, flat), -WatchPitchRadians, WatchPitchRadians);
        float alpha = 1 - Mathf.Exp(-WatchTrackingRate * dt);
        _watchYaw = Mathf.Lerp(_watchYaw, yaw, alpha);
        _watchPitch = Mathf.Lerp(_watchPitch, pitch, alpha);
        _watchTilt = Mathf.Lerp(_watchTilt, Input.HeadTilt * WatchTiltRadians, alpha);
    }

    private static void RotateJoint(Skeleton3D skeleton, int joint, Quaternion rotation) =>
        skeleton.SetBonePoseRotation(joint, skeleton.GetBonePoseRotation(joint) * rotation);
}
