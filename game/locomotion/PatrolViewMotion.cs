using Godot;
using System;
using Watcher.Domain.Locomotion;
using Move = PatrolPlayer.Movement;

internal struct CameraAngularImpulse
{
    private const float QuietRadians = .00001f;
    private Vector3 _angle, _slope;

    internal readonly bool IsActive => _angle != Vector3.Zero || _slope != Vector3.Zero;

    internal void Add(Vector3 peak, Vector3 limit)
    {
        // Reserve angular travel for existing displacement so overlapping impulses stay bounded.
        var room = (limit - _angle.Abs()).Max(Vector3.Zero) * MathF.E;
        _slope = (_slope + peak * MathF.E).Clamp(-room, room);
    }

    internal Vector3 Advance(float delta, float peakSeconds)
    {
        if (!IsActive) return Vector3.Zero;
        // The critically damped impulse response peaks at one normalized time unit.
        float time = delta / peakSeconds;
        float decay = Mathf.Exp(-time);
        _angle = (_angle + _slope * time) * decay;
        _slope *= decay;
        if (_angle.LengthSquared() + _slope.LengthSquared() < QuietRadians * QuietRadians) this = default;
        return _angle;
    }
}

internal struct PatrolViewMotion
{
    private const float LandingMinimumSpeed = 1.45f, HeavyLandingSpeed = 5.5f, FullLandingSpeed = 10f;
    private const float LandingPeakSeconds = .058f, StepPeakSeconds = .036f;
    private const float HeavyStepPace = .62f;
    private const uint LandingSeed = 0xA6A84217u;
    private const float BreathRecoverySeconds = 4f, BreathFadeSeconds = .30f;
    private const float RestedBreathsPerSecond = .24f, ExertedBreathsPerSecond = .48f;
    private const float RestedBreathLift = .0012f, ExertedBreathLift = .0028f;
    private const float IdlePace = .05f;
    private static readonly Vector3 LandingLimit = Degrees(.95f, .53f, .53f);
    private static readonly Vector3 StepLimit = Degrees(.27f, 0f, .12f);
    private static readonly Vector3 RestedBreath = Degrees(.062f, 0f, .021f);
    private static readonly Vector3 ExertedBreath = Degrees(.12f, 0f, .042f);
    private CameraAngularImpulse _landing, _step;
    private uint _landingRandom;
    private Move _previousMovement;
    private float _breathPhase, _breathPresence, _breathRecovery;

    internal void Land(float speed)
    {
        if (!float.IsFinite(speed) || speed < 0f) throw new ArgumentOutOfRangeException(nameof(speed));
        if (speed <= LandingMinimumSpeed) return;
        float strength = Mathf.SmoothStep(LandingMinimumSpeed, HeavyLandingSpeed, speed);
        float hard = Mathf.SmoothStep(HeavyLandingSpeed, FullLandingSpeed, speed);
        uint seed = NextLandingRandom();
        float yaw = LandingSide(seed, hard);
        float roll = LandingSide(seed >> 16, hard);
        _landing.Add(strength * new Vector3(-LandingLimit.X, yaw, roll), LandingLimit);
    }

    internal void Step(Stride stride)
    {
        if (_landing.IsActive || stride.Pace <= HeavyStepPace) return;
        float weight = Mathf.SmoothStep(HeavyStepPace, 1f, stride.Pace);
        _step.Add(weight * new Vector3(-StepLimit.X, 0f, stride.Left ? -StepLimit.Z : StepLimit.Z), StepLimit);
    }

    internal (Vector3 Angles, float BreathLift) Advance(Move movement, float walk, float run, float delta, bool enabled)
    {
        if (!enabled)
        {
            this = default;
            return default;
        }
        var (breath, lift) = AdvanceBreathing(movement, walk, run, delta);
        return (breath + _landing.Advance(delta, LandingPeakSeconds) + _step.Advance(delta, StepPeakSeconds), lift);
    }

    private (Vector3 Angles, float EyeLift) AdvanceBreathing(Move movement, float walk, float run, float delta)
    {
        bool ashore = _previousMovement == Move.Swimming && movement != Move.Swimming;
        bool exerting = run > IdlePace || movement == Move.Climbing || ashore;
        _previousMovement = movement;
        _breathRecovery = exerting ? BreathRecoverySeconds : Mathf.Max(0f, _breathRecovery - delta);
        bool still = (movement is Move.Standing or Move.Crouching) && walk <= IdlePace;
        _breathPresence = Mathf.MoveToward(_breathPresence, still ? 1f : 0f, delta / BreathFadeSeconds);
        if (_breathPresence == 0f) return default;
        float effort = Mathf.SmoothStep(0f, BreathRecoverySeconds, _breathRecovery);
        float rate = Mathf.Lerp(RestedBreathsPerSecond, ExertedBreathsPerSecond, effort);
        _breathPhase = Mathf.PosMod(_breathPhase + delta * Mathf.Tau * rate, Mathf.Tau);
        var (breath, cosine) = MathF.SinCos(_breathPhase);
        var peak = RestedBreath.Lerp(ExertedBreath, effort);
        float roll = 2f * breath * cosine;
        float lift = Mathf.Lerp(RestedBreathLift, ExertedBreathLift, effort) * breath * _breathPresence;
        return (_breathPresence * new Vector3(peak.X * breath, 0f, peak.Z * roll), lift);
    }

    private uint NextLandingRandom()
    {
        uint value = _landingRandom == 0 ? LandingSeed : _landingRandom;
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        return _landingRandom = value;
    }

    private static float LandingSide(uint bits, float hard)
    {
        const float MinimumDegrees = .42f, MaximumDegrees = .53f;
        float variation = (bits & 255u) / 255f;
        float sign = (bits & 256u) == 0 ? -1f : 1f;
        return sign * Mathf.DegToRad(Mathf.Lerp(MinimumDegrees, MaximumDegrees, (variation + hard) * .5f));
    }

    private static Vector3 Degrees(float pitch, float yaw, float roll) =>
        new Vector3(pitch, yaw, roll) * (Mathf.Pi / 180f);
}
