using Godot;
using System;
using Watcher.Domain.Locomotion;

internal readonly record struct PatrolViewOffset(float Bob, float Roll, float Fov, float Walk, float Run, float Air)
{
    internal Vector3 Angles { get; init; }

    internal PatrolViewOffset Blend(PatrolViewOffset target, float weight) => new PatrolViewOffset(
        Mathf.Lerp(Bob, target.Bob, weight), Mathf.Lerp(Roll, target.Roll, weight),
        Mathf.Lerp(Fov, target.Fov, weight), Mathf.Lerp(Walk, target.Walk, weight),
        Mathf.Lerp(Run, target.Run, weight), Mathf.Lerp(Air, target.Air, weight))
        { Angles = Angles.Lerp(target.Angles, weight) };
}

internal sealed class PatrolView
{
    private const float EyeLead = .098f, SprintEyeLead = .126f, SprintEyeDrop = .048f;
    private const float AirEyeLead = .12f, AirEyeDrop = .038f;
    private const float LandingBraceSeconds = .20f;
    private static readonly float StandDown = Mathf.DegToRad(77f), WalkDown = Mathf.DegToRad(73f);
    private static readonly float RunDown = Mathf.DegToRad(67f), AirDown = Mathf.DegToRad(60f);
    private static readonly float TurnWhenLookingDown = Mathf.DegToRad(25f);
    private static readonly float DownwardGazeStart = Mathf.DegToRad(42f), DownwardGazeFull = Mathf.DegToRad(64f);
    private readonly PatrolViewProfile _profile;
    private PatrolViewOffset _previous, _current;
    private PatrolViewMotion _motion;
    private bool _wasAirborne;
    private float _landingBrace;
    private float _previousBreathLift, _breathLift;

    internal PatrolView(PatrolViewProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();
        _profile = profile;
    }

    internal void Sample(Vector3 localTravel, Vector2 axes, PatrolPlayer.Movement movement,
        float walkSpeed, float runSpeed, float delta, float stepPhase, bool enableMotion)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(walkSpeed) || walkSpeed <= 0f) throw new ArgumentOutOfRangeException(nameof(walkSpeed));
        if (!float.IsFinite(runSpeed) || runSpeed <= walkSpeed) throw new ArgumentOutOfRangeException(nameof(runSpeed));
        if (!float.IsFinite(stepPhase) || stepPhase < 0f || stepPhase > 1f)
            throw new ArgumentOutOfRangeException(nameof(stepPhase));
        _previous = _current;
        bool grounded = movement is PatrolPlayer.Movement.Standing or PatrolPlayer.Movement.Walking
            or PatrolPlayer.Movement.Sprinting or PatrolPlayer.Movement.Crouching;
        var target = grounded && !axes.IsZeroApprox()
            ? GroundOffset(new Vector2(localTravel.X, localTravel.Z) / delta, axes,
                movement == PatrolPlayer.Movement.Sprinting, walkSpeed, runSpeed, stepPhase) : default;
        target = target with { Air = SampleAir(grounded, movement == PatrolPlayer.Movement.Airborne, delta) };
        float response = 1f - Mathf.Exp(-_profile.MotionResponse * delta);
        var blended = _previous.Blend(target, response);
        float maxRollStep = Mathf.DegToRad(_profile.RollDegreesPerSecond) * delta;
        var angles = SampleMotion(movement, target.Walk, target.Run, delta, enableMotion);
        _current = blended with { Roll = Mathf.MoveToward(_previous.Roll, blended.Roll, maxRollStep), Angles = angles };
    }

    internal void Land(float speed) => _motion.Land(speed);

    internal void Step(Stride stride) => _motion.Step(stride);

    private Vector3 SampleMotion(PatrolPlayer.Movement movement, float walk, float run, float delta, bool enabled)
    {
        _previousBreathLift = _breathLift;
        var (angles, lift) = _motion.Advance(movement, walk, run, delta, enabled);
        _breathLift = lift;
        return angles;
    }

    private float SampleAir(bool grounded, bool airborne, float delta)
    {
        // Ground contact comes before the animated landing tuck has recovered.
        _landingBrace = grounded ? (_wasAirborne ? LandingBraceSeconds : Mathf.Max(0f, _landingBrace - delta)) : 0f;
        _wasAirborne = airborne;
        return airborne || _landingBrace > 0f ? 1f : 0f;
    }

    private PatrolViewOffset GroundOffset(Vector2 velocity, Vector2 axes, bool fast,
        float walkSpeed, float runSpeed, float phase)
    {
        float speed = velocity.Length();
        float running = fast ? Mathf.SmoothStep(walkSpeed, runSpeed, speed) : 0f;
        float walking = Mathf.Clamp(speed / walkSpeed, 0f, 1f);
        float side = Mathf.Sign(axes.X) * Mathf.Min(Mathf.Abs(axes.X),
            Mathf.Max(0f, Mathf.Sign(axes.X) * velocity.X / walkSpeed));
        float height = 2f * _profile.StepHeight.SampleBaked(phase) - 1f;
        float amplitude = Mathf.Lerp(_profile.WalkBob, _profile.RunBob, running);
        return new(height * amplitude * walking, -Mathf.DegToRad(_profile.StrafeRollDegrees) * side,
            _profile.RunFovDegrees * running, walking, running, 0f);
    }

    internal static float DownLimit(PatrolViewOffset stride, float verticalFov) =>
        AirDownLimit(Mathf.Lerp(Mathf.Lerp(StandDown, WalkDown, stride.Walk), RunDown, stride.Run), stride.Air, verticalFov);

    internal static float AirDownLimit(float down, float air, float verticalFov) =>
        Mathf.Lerp(down, AirDown, air) - Mathf.DegToRad(Mathf.Max(0f, verticalFov - CameraComfort.DefaultVerticalFov) * .5f);

    internal static Vector3 FitAim(float pitch, float yaw, float down, Basis body, PatrolViewOffset stride)
    {
        pitch = Mathf.Max(pitch + stride.Angles.X, -down);
        // At a steep downward glance, the body catches up before the lens can swing across the collar.
        float guard = Mathf.Min(1f, stride.Walk + stride.Air) * DownwardGaze(pitch);
        float turn = Mathf.Lerp(Mathf.Pi, TurnWhenLookingDown, guard);
        float heading = Mathf.Atan2(body.Z.X, body.Z.Z);
        float difference = Mathf.AngleDifference(heading, yaw + stride.Angles.Y);
        return new(pitch, heading + Mathf.Clamp(difference, -turn, turn), stride.Roll + stride.Angles.Z);
    }

    internal static Vector3 FitEye(Vector3 eye, Vector3 center, CapsuleShape3D capsule,
        Vector3 forward, float pitch, PatrolViewOffset stride, float lensRadius)
    {
        eye.Y -= Mathf.Lerp(SprintEyeDrop * stride.Run, AirEyeDrop, stride.Air);
        var planar = (eye - center).Slide(Vector3.Up);
        float groundLead = Mathf.Lerp(EyeLead * Mathf.Max(stride.Walk, DownwardGaze(pitch)), SprintEyeLead, stride.Run);
        float lead = Mathf.Lerp(groundLead, AirEyeLead, stride.Air);
        var wanted = planar + forward * lead;
        // Reserve room for the near-plane corners at the capsule's rounded upper end.
        float radius = Mathf.Max(0, capsule.Radius - lensRadius);
        float dome = Mathf.Max(0, Mathf.Abs(eye.Y - center.Y) - (capsule.Height * .5f - capsule.Radius));
        float reach = Mathf.Sqrt(Mathf.Max(0, radius * radius - dome * dome));
        return eye + wanted.LimitLength(reach) - planar;
    }

    private static float DownwardGaze(float pitch) => Mathf.SmoothStep(DownwardGazeStart, DownwardGazeFull, -pitch);

    internal PatrolViewOffset OffsetAt(float fraction)
    {
        float weight = Mathf.Clamp(fraction, 0f, 1f);
        var offset = _previous.Blend(_current, weight);
        return offset with { Bob = offset.Bob + Mathf.Lerp(_previousBreathLift, _breathLift, weight) };
    }

    internal void ResetMotion()
    {
        _motion = default;
        _previousBreathLift = _breathLift = 0f;
        _previous = _previous with { Angles = Vector3.Zero };
        _current = _current with { Angles = Vector3.Zero };
    }

    internal void Reset(bool airborne = false)
    {
        _wasAirborne = airborne;
        _landingBrace = 0f;
        _motion = default;
        _previousBreathLift = _breathLift = 0f;
        _current = _previous = new PatrolViewOffset { Air = airborne ? 1f : 0f };
    }
}
