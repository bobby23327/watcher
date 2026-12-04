using System;

public enum LiquidRevealPhase { Dormant, Opening, Open, Closing }

public struct LiquidRevealState
{
    public const float OpeningSeconds = 0.400f;
    public const float ClosingSeconds = 0.280f;
    public const float InteractionSeconds = 0.100f;
    public const float InteractionRadius = 0.65f;
    private const float WetTailSeconds = 0.075f;
    private const float RetractionSeconds = ClosingSeconds - WetTailSeconds;
    private const float OpeningContact = 0.02f;
    private const float ClosingBrake = 0.86f;
    private const float MomentumSeconds = 0.046f;

    public LiquidRevealPhase Phase { get; private set; }
    public float Progress { get; private set; }
    public float RawTime { get; private set; }
    public float Velocity { get; private set; }
    public float FlowAccum { get; private set; }
    public float WetTrail { get; private set; }
    public float WetOpacity { get; private set; }
    public float ImpactPulse { get; private set; }
    public float ContentRetreat { get; private set; }
    public bool IsInteractive => Phase == LiquidRevealPhase.Open ||
        (Phase == LiquidRevealPhase.Opening && Progress >= InteractionRadius && _elapsed >= InteractionSeconds);

    private float _startTime, _elapsed, _momentum, _momentumTime, _headroom, _wetAtStart;

    public void Open()
    {
        if (Phase is LiquidRevealPhase.Open or LiquidRevealPhase.Opening) return;
        if (Phase == LiquidRevealPhase.Dormant) ImpactPulse = 1f;
        Begin(LiquidRevealPhase.Opening, OpeningSeconds, Invert(Progress, true, true));
    }

    public void Close()
    {
        if (Phase is LiquidRevealPhase.Dormant or LiquidRevealPhase.Closing) return;
        Begin(LiquidRevealPhase.Closing, RetractionSeconds, Invert(Progress, false, true));
        _wetAtStart = WetOpacity;
    }

    private void Begin(LiquidRevealPhase next, float duration, float time)
    {
        bool opening = next == LiquidRevealPhase.Opening;
        Phase = next;
        _startTime = time * duration;
        _elapsed = 0f;
        RawTime = time;
        _momentum = Velocity - Sample(time, opening).Speed / duration;
        _headroom = _momentum > 0f ? 1f - Progress : Progress;
        // t(1-t/T)^2 peaks at 4T/27. Leave room for the carried velocity to turn.
        _momentumTime = Math.Min(Math.Min(MomentumSeconds, duration - _startTime),
            3f * _headroom / Math.Max(Math.Abs(_momentum), 0.000001f));
    }

    public void Advance(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (Phase == LiquidRevealPhase.Dormant || seconds == 0f) return;

        _elapsed += seconds;
        ImpactPulse *= MathF.Exp(-11f * seconds);
        bool closing = Phase == LiquidRevealPhase.Closing;
        float retreatTarget = closing ? 0.20f : 0f;
        ContentRetreat = Approach(ContentRetreat, retreatTarget, closing ? 29f : 24f, seconds);
        if (Phase == LiquidRevealPhase.Open) return;

        float duration = closing ? RetractionSeconds : OpeningSeconds;
        float curveTime = _startTime + _elapsed;
        AdvanceFront(curveTime, duration, !closing);
        if (closing) AdvanceRetraction(curveTime, seconds);
        else AdvanceDeposit(curveTime, seconds);
    }

    private void AdvanceFront(float time, float duration, bool opening)
    {
        RawTime = Math.Min(time / duration, 1f);
        var (radius, slope) = Sample(RawTime, opening);
        float velocity = slope / duration;
        if (_elapsed < _momentumTime)
        {
            float t = _elapsed / _momentumTime;
            float remaining = 1f - t;
            float offset = _momentum * _elapsed * remaining * remaining;
            float offsetSpeed = _momentum * remaining * (1f - 3f * t);
            float limit = (_momentum > 0f ? 1f - radius : radius) / _headroom;
            float limitSpeed = (_momentum > 0f ? -velocity : velocity) / _headroom;
            radius += offset * limit;
            velocity += offsetSpeed * limit + offset * limitSpeed;
        }

        radius = Math.Clamp(radius, 0f, 1f);
        FlowAccum += radius - Progress;
        Progress = radius;
        Velocity = velocity;
    }

    private void AdvanceDeposit(float time, float seconds)
    {
        WetTrail = Approach(WetTrail, Progress, 28f, seconds);
        WetOpacity = Approach(WetOpacity, 1f, 28f, seconds);
        if (time < OpeningSeconds || _elapsed < InteractionSeconds) return;
        Phase = LiquidRevealPhase.Open;
        WetTrail = 1f;
        WetOpacity = 1f;
    }

    private void AdvanceRetraction(float time, float seconds)
    {
        float tailTime = Math.Max(0f, time - RetractionSeconds);
        float retreatStep = Math.Clamp(seconds - tailTime, 0f, seconds);
        WetTrail = Approach(WetTrail, Progress, 9.5f, retreatStep);
        float fade = Math.Clamp(tailTime / WetTailSeconds, 0f, 1f);
        WetOpacity = _wetAtStart * (1f - fade * fade * (3f - 2f * fade));
        if (fade < 1f) return;
        WetTrail = WetOpacity = ContentRetreat = ImpactPulse = 0f;
        Phase = LiquidRevealPhase.Dormant;
    }

    private static float Approach(float current, float target, float rate, float seconds) =>
        target + (current - target) * MathF.Exp(-rate * seconds);

    public static float InvertOpenCurve(float p) => Invert(p, true, false);
    public static float InvertCloseCurve(float p) => Invert(p, false, false);

    private static float Invert(float p, bool opening, bool motionClock)
    {
        if (!float.IsFinite(p) || p < 0f || p > 1f) throw new ArgumentOutOfRangeException(nameof(p));
        if (p == 0f) return opening ? 0f : 1f;
        if (p == 1f) return opening ? 1f : 0f;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float radius = motionClock ? Sample(mid, opening).Radius : Curve(mid, opening).Radius;
            if ((radius < p) == opening) lo = mid;
            else hi = mid;
        }
        return (lo + hi) * 0.5f;
    }

    private static (float Radius, float Speed) Curve(float u, bool opening)
    {
        if (!opening)
        {
            float power = MathF.Pow(u, 1.9f);
            return (1f - power * u * (0.35f + 0.65f * u), -power * (1.015f + 2.535f * u));
        }
        float left = 1f - u;
        float viscosity = MathF.Pow(left, 2.8f) * MathF.Exp(-2.4f * u);
        return (1f - viscosity * left, viscosity * (3.8f + 2.4f * left));
    }

    private static (float Radius, float Speed) Sample(float u, bool opening)
    {
        // The contact and final braking ramps make rest-to-motion joins differentiable.
        if (opening && u < OpeningContact)
        {
            float t = u / OpeningContact;
            var (p, v) = Curve(u * t * (2f - t), true);
            return (p, v * t * (4f - 3f * t));
        }
        if (!opening && u > ClosingBrake)
        {
            float t = (u - ClosingBrake) / (1f - ClosingBrake);
            var (p, v) = Curve(ClosingBrake + (1f - ClosingBrake) * t * (1f + t - t * t), false);
            return (p, v * (1f + 2f * t - 3f * t * t));
        }
        return Curve(u, opening);
    }
}
