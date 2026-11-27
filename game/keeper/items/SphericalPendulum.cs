using Godot;

internal struct SphericalPendulum
{
    private const float Gravity = 9.81f, MaxSubstep = 1f / 120f;
    private Vector3 _direction, _velocity;

    internal Vector3 Step(Vector3 restDown, Vector3 acceleration, Vector3 wind, HeldItemRigProfile profile, float delta)
    {
        if (_direction.IsZeroApprox()) _direction = restDown;
        // A suspended mass feels gravity, quadratic air drag and the opposite of its pivot's acceleration.
        var load = Vector3.Down * Gravity - acceleration + wind * (wind.Length() * profile.WindDrag);
        float length = profile.PendulumLength;
        float friction = 2 * profile.DampingRatio * Mathf.Sqrt(Gravity / length);
        float limit = Mathf.DegToRad(profile.SwingLimitDegrees);
        float remaining = Mathf.Min(delta, .12f);
        while (remaining > 0)
        {
            float dt = Mathf.Min(MaxSubstep, remaining);
            _velocity += (load.Slide(_direction) / length - friction * _velocity) * dt;
            _direction = (_direction + _velocity * dt).Normalized();
            _velocity = _velocity.Slide(_direction);
            LimitCone(restDown, limit);
            remaining -= dt;
        }
        return _direction;
    }

    private void LimitCone(Vector3 rest, float limit)
    {
        if (rest.Dot(_direction) >= Mathf.Cos(limit)) return;
        var radial = _direction.Slide(rest);
        if (radial.IsZeroApprox()) radial = rest.Cross(Mathf.Abs(rest.X) < .8f ? Vector3.Right : Vector3.Up);
        radial = radial.Normalized();
        _direction = rest * Mathf.Cos(limit) + radial * Mathf.Sin(limit);
        var outward = radial * Mathf.Cos(limit) - rest * Mathf.Sin(limit);
        _velocity = _velocity.Slide(_direction);
        _velocity -= outward * Mathf.Max(0, _velocity.Dot(outward));
    }
}
