using Godot;

internal readonly record struct BoatSlam(Vector3 Position, Vector2 Forward, float Strength);

internal sealed class BoatBowImpact(float mass)
{
    private const float ArmClearance = -0.04f;
    private const float StrikeDepth = 0.018f;
    private const float MinimumApproach = 1.35f;
    private const float FullApproach = 3.5f;
    private const float ImpulseSeconds = 0.07f;
    private const float RepeatSeconds = 0.32f;
    private const float MaximumVerticalKickMetersPerSecond = 0.25f;

    private struct Contact
    {
        internal float Depth;
        internal bool Airborne;
    }

    private Contact _port, _starboard;
    private float _remainingImpulse;
    private float _cooldown;
    private float _impulse;
    private Vector3 _localLever;
    private Vector3 _strikePosition, _strikeLever;
    private float _strikeWeight, _strikeStrength;
    private bool _hasHistory;

    internal BoatSlam Strike { get; private set; }

    internal void Begin(float delta)
    {
        _cooldown = Mathf.Max(0f, _cooldown - delta);
        Strike = default;
        _strikePosition = _strikeLever = Vector3.Zero;
        _strikeWeight = _strikeStrength = 0f;
    }

    internal void Observe(Vector4 probe, Vector3 point, float waterHeight, float surfaceRise, float inverseDelta)
    {
        ref Contact contact = ref (probe.X < 0f ? ref _port : ref _starboard);
        float depth = waterHeight - point.Y;
        float closeRate = (depth - contact.Depth) * inverseDelta;
        contact.Depth = depth;
        if (depth < ArmClearance) contact.Airborne = true;
        if (!contact.Airborne || depth < StrikeDepth) return;
        contact.Airborne = false;
        if (!_hasHistory || _cooldown > 0f || Mathf.Abs(surfaceRise) > BoatWavePreview.MaximumContinuousRiseRate) return;
        float strength = Mathf.SmoothStep(MinimumApproach, FullApproach, closeRate);
        if (strength <= 0f) return;
        _strikePosition += (point with { Y = waterHeight }) * strength;
        _strikeLever += new Vector3(probe.X, probe.Y, probe.Z) * strength;
        _strikeWeight += strength;
        _strikeStrength = Mathf.Max(_strikeStrength, strength);
    }

    internal (float Lift, Vector3 Moment) Resolve(Transform3D pose, Vector3 centerOfMass, float delta)
    {
        _hasHistory = true;
        if (_strikeWeight > 0f) StartStrike(pose);
        if (_remainingImpulse <= 0f) return default;
        float before = _remainingImpulse / ImpulseSeconds;
        _remainingImpulse = Mathf.Max(0f, _remainingImpulse - delta);
        float after = _remainingImpulse / ImpulseSeconds;
        float lift = _impulse * (before * before - after * after) / delta;
        return (lift, (pose.Basis * (_localLever - centerOfMass)).Cross(Vector3.Up * lift));
    }

    private void StartStrike(Transform3D pose)
    {
        _localLever = _strikeLever / _strikeWeight;
        _impulse = _strikeStrength * mass * MaximumVerticalKickMetersPerSecond;
        _remainingImpulse = ImpulseSeconds;
        _cooldown = RepeatSeconds;
        Strike = new(_strikePosition / _strikeWeight, BoatDrive.Forward(pose.Basis.GetEuler().Y), _strikeStrength);
    }

    internal void Reset()
    {
        _port = _starboard = default;
        _remainingImpulse = _cooldown = 0f;
        _hasHistory = false;
        Strike = default;
    }
}
