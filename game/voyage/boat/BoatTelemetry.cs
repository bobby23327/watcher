using Godot;

internal readonly record struct BoatTelemetry(ulong Tick, float SpeedThroughWater, float WheelAngle,
    float LeverPosition, BoatGear Gear, float Throttle, BoatEngineMode EngineMode, float EngineRpm,
    float ShaftLoad, float PropellerGrip, float PlaningBlend, float BowSlamStrength, Vector3 ApparentGravity,
    Vector3 LocalSpin, Vector3 LocalAngularAcceleration)
{
    internal float RudderAngle { get; init; }
    internal float WheelVisualDeg { get; init; }
    internal float VisualJitterDeg { get; init; }
    internal float SteerDemand { get; init; }
    internal float Effort01 { get; init; }
    internal float WiperAngleRadians { get; init; }
    internal float VoltageScale { get; init; }
    internal float BilgeLiters { get; init; }

    internal Vector3 GravityAt(Vector3 offset) => ApparentGravity - LocalAngularAcceleration.Cross(offset)
        - LocalSpin.Cross(LocalSpin.Cross(offset));
}

internal struct BoatMotionSample
{
    private Vector3 _velocity;
    private Vector3 _spin;
    private Vector3 _gravity;
    private bool _seeded;

    internal (Vector3 Gravity, Vector3 Spin, Vector3 SpinAcceleration) Observe(Basis basis, Vector3 velocity,
        Vector3 spin, float gravity, float delta)
    {
        var local = basis.Orthonormalized().Transposed();
        Vector3 acceleration = _seeded ? ((velocity - _velocity) / delta).LimitLength(24f) : Vector3.Zero;
        Vector3 spinAcceleration = _seeded ? ((spin - _spin) / delta).LimitLength(16f) : Vector3.Zero;
        Vector3 load = local * (Vector3.Down * gravity - acceleration);
        _gravity = _seeded ? _gravity.Lerp(load, 1f - Mathf.Exp(-14f * delta)) : load;
        _velocity = velocity;
        _spin = spin;
        _seeded = true;
        return (_gravity, local * spin, local * spinAcceleration);
    }
}
