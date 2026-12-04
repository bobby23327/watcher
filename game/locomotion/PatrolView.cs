using Godot;
using System;
using Watcher.Domain.Locomotion;

internal readonly record struct PatrolViewOffset(float Bob, float Roll, float Fov, float Walk, float Run)
{
    internal Vector3 Angles { get; init; }

    internal PatrolViewOffset Blend(PatrolViewOffset target, float weight) => new PatrolViewOffset(
        Mathf.Lerp(Bob, target.Bob, weight), Mathf.Lerp(Roll, target.Roll, weight),
        Mathf.Lerp(Fov, target.Fov, weight), Mathf.Lerp(Walk, target.Walk, weight),
        Mathf.Lerp(Run, target.Run, weight))
        { Angles = Angles.Lerp(target.Angles, weight) };
}

internal sealed class PatrolView
{
    private const float EyeLead = .098f, SprintEyeLead = .126f, SprintEyeDrop = .048f;
    private static readonly float WalkDown = Mathf.DegToRad(73f), RunDown = Mathf.DegToRad(67f);
    private static readonly float TurnWhenLookingDown = Mathf.DegToRad(25f);
    private readonly PatrolViewProfile _profile;
    private PatrolViewOffset _previous, _current;
    private PatrolViewMotion _motion;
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
        var groundSpeed = new Vector2(localTravel.X, localTravel.Z) / delta;
        bool grounded = movement is PatrolPlayer.Movement.Standing or PatrolPlayer.Movement.Walking
            or PatrolPlayer.Movement.Sprinting or PatrolPlayer.Movement.Crouching;
        bool fast = movement == PatrolPlayer.Movement.Sprinting;
        var target = grounded && !axes.IsZeroApprox()
            ? GroundOffset(groundSpeed, axes, fast, walkSpeed, runSpeed, stepPhase)
            : default;
        float response = 1f - Mathf.Exp(-_profile.MotionResponse * delta);
        var blended = _previous.Blend(target, response);
        float maxRollStep = Mathf.DegToRad(_profile.RollDegreesPerSecond) * delta;
        var angles = SampleMotion(movement, target.Walk, target.Run, delta, enableMotion);
        _current = blended with { Roll = Mathf.MoveToward(_previous.Roll, blended.Roll, maxRollStep), Angles = angles };
    }

    internal void SampleSpecialMovement(PatrolPlayer.Movement movement, float delta, bool enableMotion)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        _previous = new PatrolViewOffset { Angles = _current.Angles };
        _current = _previous with { Angles = SampleMotion(movement, 0f, 0f, delta, enableMotion) };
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
            _profile.RunFovDegrees * running, walking, running);
    }

    internal static Vector3 FitAim(float pitch, float yaw, float idleDown, Basis body, PatrolViewOffset stride)
    {
        float down = Mathf.Lerp(Mathf.Lerp(idleDown, WalkDown, stride.Walk), RunDown, stride.Run);
        pitch = Mathf.Max(pitch + stride.Angles.X, -down);
        // At a steep downward glance, the body catches up before the lens can swing across the collar.
        float guard = stride.Walk * Mathf.SmoothStep(Mathf.DegToRad(42f), Mathf.DegToRad(64f), -pitch);
        float turn = Mathf.Lerp(Mathf.Pi, TurnWhenLookingDown, guard);
        float heading = Mathf.Atan2(body.Z.X, body.Z.Z);
        float difference = Mathf.AngleDifference(heading, yaw + stride.Angles.Y);
        return new(pitch, heading + Mathf.Clamp(difference, -turn, turn), stride.Roll + stride.Angles.Z);
    }

    internal static Vector3 FitEye(Vector3 eye, Vector3 center, CapsuleShape3D capsule,
        Vector3 forward, PatrolViewOffset stride, float lensRadius)
    {
        eye.Y -= SprintEyeDrop * stride.Run;
        var planar = (eye - center).Slide(Vector3.Up);
        var wanted = planar + forward * Mathf.Lerp(EyeLead * stride.Walk, SprintEyeLead, stride.Run);
        // Reserve room for the near-plane corners at the capsule's rounded upper end.
        float radius = Mathf.Max(0, capsule.Radius - lensRadius);
        float dome = Mathf.Max(0, Mathf.Abs(eye.Y - center.Y) - (capsule.Height * .5f - capsule.Radius));
        float reach = Mathf.Sqrt(Mathf.Max(0, radius * radius - dome * dome));
        return eye + wanted.LimitLength(reach) - planar;
    }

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

    internal void Reset()
    {
        _motion = default;
        _previousBreathLift = _breathLift = 0f;
        _current = _previous = default;
    }
}
