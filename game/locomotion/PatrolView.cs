using Godot;
using System;

internal readonly record struct PatrolViewOffset(float Bob, float Roll, float Fov)
{
    internal PatrolViewOffset Blend(PatrolViewOffset target, float weight) => new(
        Mathf.Lerp(Bob, target.Bob, weight), Mathf.Lerp(Roll, target.Roll, weight),
        Mathf.Lerp(Fov, target.Fov, weight));
}

internal sealed class PatrolView
{
    private readonly PatrolViewProfile _profile;
    private PatrolViewOffset _previous, _current;

    internal PatrolView(PatrolViewProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();
        _profile = profile;
    }

    internal void Sample(Vector3 localTravel, Vector2 axes, bool grounded, bool fast,
        float walkSpeed, float runSpeed, float delta, float stepPhase)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(walkSpeed) || walkSpeed <= 0f) throw new ArgumentOutOfRangeException(nameof(walkSpeed));
        if (!float.IsFinite(runSpeed) || runSpeed <= walkSpeed) throw new ArgumentOutOfRangeException(nameof(runSpeed));
        if (!float.IsFinite(stepPhase) || stepPhase < 0f || stepPhase > 1f)
            throw new ArgumentOutOfRangeException(nameof(stepPhase));
        _previous = _current;
        var groundSpeed = new Vector2(localTravel.X, localTravel.Z) / delta;
        var target = grounded && !axes.IsZeroApprox()
            ? GroundOffset(groundSpeed, axes, fast, walkSpeed, runSpeed, stepPhase)
            : default;
        float response = 1f - Mathf.Exp(-_profile.MotionResponse * delta);
        var blended = _previous.Blend(target, response);
        float maxRollStep = Mathf.DegToRad(_profile.RollDegreesPerSecond) * delta;
        _current = blended with { Roll = Mathf.MoveToward(_previous.Roll, blended.Roll, maxRollStep) };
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
            _profile.RunFovDegrees * running);
    }

    internal PatrolViewOffset OffsetAt(float fraction) => _previous.Blend(_current, Mathf.Clamp(fraction, 0f, 1f));

    internal void Reset() => _current = _previous = default;
}
