using Godot;

internal struct BoatSpring
{
    internal float Position { get; private set; }
    internal float Velocity { get; private set; }

    internal void Step(float target, float frequency, float damping, float delta)
    {
        float omega = Mathf.Tau * frequency;
        float offset = Position - target;
        float drag = damping * omega;
        float decay = Mathf.Exp(-drag * delta);
        float rate = Velocity;
        float phase = omega * Mathf.Sqrt(1f - damping * damping);
        float cosine = Mathf.Cos(phase * delta);
        float sineOverPhase = phase > 0f ? Mathf.Sin(phase * delta) / phase : delta;
        Position = target + decay * (offset * cosine + (rate + drag * offset) * sineOverPhase);
        Velocity = decay * (rate * cosine - (drag * rate + omega * omega * offset) * sineOverPhase);
    }

    internal void Limit(float range)
    {
        if (Mathf.Abs(Position) > range) Reset(Mathf.Clamp(Position, -range, range));
    }

    internal void Reset(float position = 0f)
    {
        Position = position;
        Velocity = 0f;
    }
}
