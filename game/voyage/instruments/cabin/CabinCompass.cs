using Godot;

internal struct CabinCompass
{
    private const float MaxReefDeflection = 0.98f;
    private const float LiquidResponse = 5.2f;
    private const float FloatTravel = 0.10f;
    private const float FloatResponse = 4.4f;
    private const float MinFloatAccelerationSquared = 0.04f;
    private float _velocity;
    internal float Heading { get; private set; }
    internal Vector2 FloatTilt { get; private set; }

    internal static float ReefDeviation(float strength, float waveSeconds)
    {
        float sway = 0.67f + 0.23f * Mathf.Sin(waveSeconds * 1.5f) + 0.10f * Mathf.Sin(waveSeconds * 4.7f);
        return MaxReefDeflection * strength * sway;
    }

    internal void Follow(float heading, float offset, Vector3 apparentGravity, float delta)
    {
        float target = Wrap(Wrap(heading) + Wrap(offset));
        var tilt = FloatTarget(apparentGravity, delta);
        if (delta == 0f)
        {
            Heading = target;
            FloatTilt = tilt;
            _velocity = 0f;
            return;
        }

        float elapsed = Mathf.Min(delta, 1f);
        float error = Mathf.AngleDifference(target, Heading);
        float transient = (_velocity + LiquidResponse * error) * elapsed;
        float retention = Mathf.Exp(-LiquidResponse * elapsed);
        Heading = Wrap(target + (error + transient) * retention);
        _velocity = (_velocity - LiquidResponse * transient) * retention;
        FloatTilt = FloatTilt.Lerp(tilt, 1f - Mathf.Exp(-FloatResponse * delta));
    }

    private readonly Vector2 FloatTarget(Vector3 gravity, float delta)
    {
        if (gravity.LengthSquared() < MinFloatAccelerationSquared)
            return delta == 0f ? Vector2.Zero : FloatTilt;
        var tilt = new Vector2(Mathf.Atan2(-gravity.Z, -gravity.Y), Mathf.Atan2(gravity.X, -gravity.Y));
        return tilt.Clamp(Vector2.One * -FloatTravel, Vector2.One * FloatTravel);
    }

    private static float Wrap(float heading) => Mathf.PosMod(heading, Mathf.Tau);
}
