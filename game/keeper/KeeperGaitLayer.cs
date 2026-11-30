using Godot;
using System;

// Anticipation, overshoot and lean around starts, stops and turns, plus a subtle spine twist in the step cycle.
// The lean is one damped spring in the body's horizontal plane (X right, Y back) that inclines the trunk.
internal sealed class KeeperGaitLayer : IKeeperBodyLayer
{
    // Under-damped so a stop shows one small backward rebound and no visible second swing.
    private const float LeanFrequency = 1.5f, LeanDampingRatio = .5f, MaximumSpringStep = 1f / 120f;
    private const float HeadingSpeed = .08f;
    // Speeding up leans the trunk ahead of the feet; braking lets the trunk carry on and spring back.
    private const float StartLean = .085f, StartAccelerationReference = 12f, BrakeKick = .32f;
    private const float TurnLean = .06f, TurnAccelerationReference = 6f;
    private const float YawRateResponse = 10f, MaximumYawRate = 12f;
    private const float TwistYawRateReference = 3f, ChestTwistLead = .045f, PelvisTwistLag = .025f;
    private const float CycleTwist = .012f, SprintCycleTwist = .006f, PelvisCycleShare = .6f;
    // Phase offsets match the authored walk clip's pelvis and chest yaw so the twist deepens its counter-rotation.
    private const float PelvisTwistPhase = .18f, ChestTwistPhase = .45f;
    private const float SprintLean = .022f;
    private const float PelvisLeanShare = .4f, ChestLeanShare = .7f, HipLeanShift = .1f, LeanDrop = .15f;
    private const float HeadCounter = .7f, GroundBlendRate = 5f, PelvisOffsetLimit = .018f;
    // The lens rides above the collar; a steep downward view would otherwise see the trunk lean into it.
    private const float ClearViewPitch = .3f, YieldedViewPitch = .65f;
    private static readonly float BodyAngleLimit = Mathf.DegToRad(4.6f), HeadAngleLimit = Mathf.DegToRad(2.3f);
    private static readonly Vector2 Ahead = new(0, -1);

    private Vector2 _lean, _leanVelocity, _heading = Ahead;
    private float _yaw, _yawRate, _speed, _ground;

    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context)
    {
        float dt = context.Dt;
        if (!float.IsFinite(dt) || dt < 0)
            throw new ArgumentOutOfRangeException(nameof(context), dt, "The gait layer needs a non-negative frame time.");
        bool ground = context.Locomotion.Mode == KeeperBaseMotion.Ground;
        if (context.Reset) Reset(context.Player.VoyageYaw, Planar(context.Motion.Travel).Length(), ground);
        else if (dt > 0) Advance(context, ground, dt);
        return Add(frame, Body(context.Locomotion), ViewClearance(context.Motion.Aim));
    }

    private void Reset(float yaw, float speed, bool ground)
    {
        _lean = _leanVelocity = Vector2.Zero;
        _heading = Ahead;
        _yaw = yaw;
        _yawRate = 0;
        _speed = speed;
        _ground = ground ? 1 : 0;
    }

    private void Advance(in KeeperLayerContext context, bool ground, float dt)
    {
        TrackYaw(context.Player.VoyageYaw, ground, dt);
        _ground = Mathf.MoveToward(_ground, ground ? 1 : 0, GroundBlendRate * dt);
        var travel = Planar(context.Motion.Travel);
        float speed = travel.Length();
        // Speed loss rather than signed acceleration drives the stop, so reversing never reads as braking twice.
        float braking = ground ? Mathf.Max(0, _speed - speed) / dt : 0;
        _speed = speed;
        if (speed > HeadingSpeed) _heading = travel / speed;
        if (!ground) travel = Vector2.Zero;
        var local = context.Player.GlobalBasis.Orthonormalized().Transposed();
        float along = ground ? Planar(local * context.Motion.Acceleration).Dot(_heading) : 0;
        float start = StartLean * Mathf.SmoothStep(0, StartAccelerationReference, along);
        IntegrateLean(_heading * start + TurnLeanTarget(travel), _heading * (BrakeKick * braking), dt);
    }

    private void TrackYaw(float yaw, bool ground, float dt)
    {
        float rate = Mathf.Clamp(Mathf.AngleDifference(_yaw, yaw) / dt, -MaximumYawRate, MaximumYawRate);
        _yaw = yaw;
        _yawRate = Mathf.Lerp(_yawRate, ground ? rate : 0, 1 - Mathf.Exp(-YawRateResponse * dt));
    }

    // Leans toward the centre of the walked arc; turning on the spot has no centripetal load.
    private Vector2 TurnLeanTarget(Vector2 travel)
    {
        var centripetal = new Vector2(_yawRate * travel.Y, -_yawRate * travel.X);
        float load = centripetal.Length();
        if (load <= Mathf.Epsilon) return Vector2.Zero;
        return centripetal / load * (TurnLean * MathF.Tanh(load / TurnAccelerationReference));
    }

    private void IntegrateLean(Vector2 target, Vector2 drive, float dt)
    {
        float omega = Mathf.Tau * LeanFrequency;
        int steps = Mathf.CeilToInt(dt / MaximumSpringStep);
        float step = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            var force = omega * omega * (target - _lean) - 2 * LeanDampingRatio * omega * _leanVelocity + drive;
            _leanVelocity += force * step;
            _lean += _leanVelocity * step;
        }
    }

    private (Vector3 Offset, Vector3 Pelvis, Vector3 Chest) Body(KeeperLocomotionAnimation locomotion)
    {
        var lean = new Vector3(_lean.Y, 0, -_lean.X);
        float twist = MathF.Tanh(_yawRate / TwistYawRateReference);
        float cycle = locomotion.Gait * (CycleTwist + SprintCycleTwist * locomotion.Sprint);
        float phase = locomotion.Phase;
        float pelvisYaw = -PelvisTwistLag * twist - PelvisCycleShare * cycle * Mathf.Cos(phase - PelvisTwistPhase);
        float chestYaw = ChestTwistLead * twist + cycle * Mathf.Cos(phase - ChestTwistPhase);
        float sprintPitch = -SprintLean * locomotion.Sprint * locomotion.Gait;
        var pelvis = lean * PelvisLeanShare + Vector3.Up * pelvisYaw;
        var chest = lean * ChestLeanShare + new Vector3(sprintPitch, chestYaw, 0);
        var offset = new Vector3(_lean.X * HipLeanShift, -LeanDrop * _lean.Length(), _lean.Y * HipLeanShift);
        return (offset * _ground, pelvis * _ground, chest * _ground);
    }

    // The head takes back most of the added trunk motion so the gaze stays steady.
    private static KeeperMotionFrame Add(KeeperMotionFrame frame, (Vector3 Offset, Vector3 Pelvis, Vector3 Chest) body,
        float weight)
    {
        var pelvis = Soft(body.Pelvis, BodyAngleLimit) * weight;
        var chest = Soft(body.Chest, BodyAngleLimit) * weight;
        return frame with
        {
            PelvisOffset = frame.PelvisOffset + SoftLength(body.Offset, PelvisOffsetLimit) * weight,
            PelvisAngles = frame.PelvisAngles + pelvis,
            ChestAngles = frame.ChestAngles + chest,
            HeadAngles = frame.HeadAngles + SoftLength(-HeadCounter * (pelvis + chest), HeadAngleLimit),
        };
    }

    private static float ViewClearance(float aim) => 1 - Mathf.SmoothStep(ClearViewPitch, YieldedViewPitch, -aim);

    private static Vector2 Planar(Vector3 value) => new(value.X, value.Z);

    private static Vector3 Soft(Vector3 angles, float limit) =>
        new(Soft(angles.X, limit), Soft(angles.Y, limit), Soft(angles.Z, limit));

    private static Vector3 SoftLength(Vector3 value, float limit)
    {
        float length = value.Length();
        return length > Mathf.Epsilon ? value * (Soft(length, limit) / length) : Vector3.Zero;
    }

    private static float Soft(float value, float limit) => limit * MathF.Tanh(value / limit);
}
