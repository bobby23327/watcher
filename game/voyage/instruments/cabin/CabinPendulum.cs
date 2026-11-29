using Godot;

internal struct CabinPendulum(float lengthMeters, float drag, float stop)
{
    private const float MaxIntegrationStep = 1f / 120f;
    private const float MaxApparentAcceleration = 30f;
    private const float MinResetAccelerationSquared = 0.04f;
    private const float MaxFollowSeconds = 0.25f;
    private float _velocity;
    internal float Angle { get; private set; }

    internal float Follow(Vector2 gravity, float delta)
    {
        if (delta == 0f)
        {
            Angle = gravity.LengthSquared() >= MinResetAccelerationSquared
                ? Mathf.Clamp(Mathf.Atan2(gravity.X, -gravity.Y), -stop, stop) : 0f;
            _velocity = 0f;
            return 0f;
        }

        float elapsed = Mathf.Min(delta, MaxFollowSeconds);
        int steps = Mathf.CeilToInt(elapsed / MaxIntegrationStep);
        float step = elapsed / steps;
        float retention = Mathf.Exp(-drag * step);
        gravity = gravity.Clamp(Vector2.One * -MaxApparentAcceleration, Vector2.One * MaxApparentAcceleration);
        float impact = 0f;
        for (int i = 0; i < steps; i++)
            impact = Mathf.Max(impact, Advance(gravity, step, retention));
        return impact;
    }

    private float Advance(Vector2 gravity, float step, float retention)
    {
        float torque = gravity.X * Mathf.Cos(Angle) + gravity.Y * Mathf.Sin(Angle);
        _velocity = _velocity * retention + torque / lengthMeters * (1f - retention) / drag;
        float next = Angle + _velocity * step;
        if (Mathf.Abs(next) < stop)
        {
            Angle = next;
            return 0f;
        }

        float impact = Mathf.Abs(Angle) < stop ? Mathf.Abs(_velocity) : 0f;
        Angle = Mathf.Clamp(next, -stop, stop);
        _velocity = 0f;
        return impact;
    }
}
