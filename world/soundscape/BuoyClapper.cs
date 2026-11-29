using Godot;

internal struct BuoyClapper
{
    private const float StopAngle = 0.13f;
    private const float Spring = 31f, Damping = 2.5f, Gravity = 36f;
    private const float MaximumStep = 1f / 120;
    private const int MaximumSteps = 8;
    private Vector2 _angle, _velocity;

    internal float Advance(Vector2 hullTilt, float seconds)
    {
        int steps = Mathf.Clamp(Mathf.CeilToInt(seconds / MaximumStep), 1, MaximumSteps);
        float step = Mathf.Min(seconds / steps, MaximumStep);
        float impact = 0;
        for (int i = 0; i < steps; i++) impact = Mathf.Max(impact, Step(hullTilt, step));
        return impact;
    }

    private float Step(Vector2 tilt, float delta)
    {
        _velocity += (Gravity * tilt - Spring * _angle - Damping * _velocity) * delta;
        _angle += _velocity * delta;
        if (_angle.LengthSquared() < StopAngle * StopAngle) return 0;
        var stop = _angle.Normalized();
        _angle = stop * StopAngle;
        float speed = _velocity.Dot(stop);
        if (speed <= 0) return 0;
        _velocity -= stop * (1.28f * speed);
        return Mathf.SmoothStep(0.11f, 1.4f, speed);
    }
}
