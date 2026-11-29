using Godot;

internal sealed class BoatPlaning
{
    internal const float EngageSpeed = 7.8f;
    private const float ReleaseSpeed = 6.5f;
    private const float EngageSeconds = 0.30f;
    private const float ReleaseSeconds = 0.35f;
    private const float TransitionSeconds = 0.55f;
    private const float LiftCoefficient = 0.020f;
    private const float MaximumLiftPressure = 1_750f;
    private const float FullContactDepth = 0.12f;
    private const float TrimArmMeters = 3.42f;
    private const float SteadyPitchDampingArmSeconds = 2.15f;
    private const float CrestPitchDampingArmSeconds = 4.6f;
    private const float MaximumPitchMomentPerNewton = 4.4f;
    private static readonly float TrimReliefBegins = Mathf.Sin(Mathf.DegToRad(5f));
    private static readonly float TrimReliefEnds = Mathf.Sin(Mathf.DegToRad(17f));
    private bool _engaged;
    private float _dwell;

    internal float Blend { get; private set; }

    internal void Advance(float ahead, float delta)
    {
        bool crossing = _engaged ? ahead <= ReleaseSpeed : ahead >= EngageSpeed;
        _dwell = crossing ? _dwell + delta : 0f;
        if (_dwell >= (_engaged ? ReleaseSeconds : EngageSeconds))
        {
            _engaged = !_engaged;
            _dwell = 0f;
        }
        Blend = Mathf.MoveToward(Blend, _engaged ? 1f : 0f, delta / TransitionSeconds);
    }

    internal float LiftPressure(float ahead)
    {
        float speed = Mathf.Max(0f, ahead);
        float pressure = 0.5f * BoatBuoyancy.SeawaterDensity * speed * speed;
        return Blend * Mathf.Min(LiftCoefficient * pressure, MaximumLiftPressure);
    }

    internal static float WetLift(float pressure, float area, float depth) =>
        pressure * area * Mathf.SmoothStep(0f, FullContactDepth, depth);

    internal static Vector3 PitchMoment(Basis hull, Vector3 spin, float lift)
    {
        // A steep face already raises the bow. As trim increases, the wetted stern resists further rotation.
        float crestTrim = Mathf.SmoothStep(TrimReliefBegins, TrimReliefEnds, -hull.Z.Y);
        float damping = Mathf.Lerp(SteadyPitchDampingArmSeconds, CrestPitchDampingArmSeconds, crestTrim);
        float arm = TrimArmMeters * (1f - crestTrim) - damping * spin.Dot(hull.X);
        return hull.X * (lift * Mathf.Clamp(arm, -MaximumPitchMomentPerNewton, MaximumPitchMomentPerNewton));
    }

    internal void Reset()
    {
        _engaged = false;
        _dwell = 0f;
        Blend = 0f;
    }

    internal void RestoreAtSpeed(float ahead)
    {
        _engaged = ahead >= EngageSpeed;
        _dwell = 0f;
        Blend = _engaged ? 1f : 0f;
    }
}
