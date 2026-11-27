using Godot;
using System;

internal sealed class BoatBuoyancy
{
    private const float SeawaterDensity = 1025f;
    private const float CenterOfMassHeight = -0.19f;
    private const float LiftLimitHeight = 0.54f;
    private const float VerticalDragSeconds = 0.31f;
    private const float PitchDragGain = 1.22f;
    private const float RollDragGain = 1.38f;
    private const float ReserveLiftGain = 1f;
    private const float ReserveDragSeconds = 0.10f;
    private const float WaveLeadSeconds = 0.17f;
    private const float WaveLeadFilterSeconds = 0.13f;
    private const float MaximumWaveLeadMeters = 0.30f;

    private readonly Vector4[] _probes;
    private readonly (float Height, float Lead)[] _waveHistory;
    private readonly BoatWavePreview _preview;
    private readonly BoatBowImpact _bowImpact;
    private readonly float _bowProbeZ;
    private readonly float _pressurePerMeter;
    private bool _hasWaveHistory;
    internal float Mass { get; }
    internal Vector3 CenterOfMass { get; }
    internal float YawInertia { get; }
    internal BoatSlam Strike => _bowImpact.Strike;

    internal BoatBuoyancy(Vector4[] probes, float gravity)
    {
        ArgumentNullException.ThrowIfNull(probes);
        if (probes.Length == 0 || !float.IsFinite(gravity) || gravity <= 0f)
            throw new ArgumentException("The launch needs flotation probes and positive gravity.");
        float volume = 0f;
        float moment = 0f;
        float yawMoment = 0f;
        float bowProbeZ = float.PositiveInfinity;
        foreach (var probe in probes)
        {
            if (!probe.IsFinite() || probe.Y >= 0f || probe.W <= 0f)
                throw new ArgumentException("Flotation probes need a submerged base and a positive area.", nameof(probes));
            float displacement = -probe.Y * probe.W;
            volume += displacement;
            moment += displacement * probe.Z;
            yawMoment += displacement * (probe.X * probe.X + probe.Z * probe.Z);
            bowProbeZ = Mathf.Min(bowProbeZ, probe.Z);
        }
        _probes = probes;
        _waveHistory = new (float, float)[probes.Length];
        _pressurePerMeter = SeawaterDensity * gravity;
        Mass = volume * SeawaterDensity;
        CenterOfMass = new(0f, CenterOfMassHeight, moment / volume);
        YawInertia = SeawaterDensity * (yawMoment - moment * CenterOfMass.Z);
        _preview = new BoatWavePreview(probes, CenterOfMass.Z);
        _bowProbeZ = bowProbeZ;
        _bowImpact = new(Mass);
    }

    internal void ResetWavePrediction()
    {
        _hasWaveHistory = false;
        _preview.Reset();
        _bowImpact.Reset();
    }

    internal (Vector3 Force, Vector3 Torque) Evaluate(Transform3D pose, Vector3 velocity, Vector3 spin,
        Func<Vector2, float> surfaceHeight, float? sharedHeight, float delta)
    {
        bool observe = !sharedHeight.HasValue;
        float blend = AdvanceWavePreview(pose, surfaceHeight, delta, observe);
        _bowImpact.Begin(delta);
        var (lift, torque) = EvaluateProbes(pose, velocity.Y, spin, surfaceHeight, sharedHeight, blend, 1f / delta);
        _hasWaveHistory = observe;
        if (!observe) return (Vector3.Up * lift, torque);
        var (impactLift, impactMoment) = _bowImpact.Resolve(pose, CenterOfMass, delta);
        return (Vector3.Up * (lift + impactLift), torque + impactMoment);
    }

    private (float Lift, Vector3 Torque) EvaluateProbes(Transform3D pose, float verticalSpeed, Vector3 spin,
        Func<Vector2, float> surfaceHeight, float? sharedHeight, float blend, float inverseDelta)
    {
        float lift = 0f;
        Vector3 torque = Vector3.Zero;
        Vector3 center = pose.Basis * CenterOfMass;
        var wetSpin = SpinForWaterDrag(spin, pose.Basis.Z);
        for (int i = 0; i < _probes.Length; i++)
        {
            var probe = _probes[i];
            var offset = pose.Basis * new Vector3(probe.X, probe.Y, probe.Z);
            var point = pose.Origin + offset;
            float height = sharedHeight ?? surfaceHeight(new(point.X, point.Z));
            if (!float.IsFinite(height)) throw new InvalidOperationException("Flotation requires a finite water height.");
            float lead = sharedHeight.HasValue ? 0f : ObserveProbe(i, probe, point, height, blend, inverseDelta);
            float depth = height - point.Y;
            if (depth <= 0f) continue;
            // Vertical forces act through the submerged column's center, relative to the rigid body's center of mass.
            float submerged = Mathf.Min(depth, LiftLimitHeight - probe.Y);
            var lever = offset + pose.Basis.Y * (submerged * 0.5f) - center;
            float force = ProbeLift(probe, depth, lead, verticalSpeed + wetSpin.Cross(lever).Y);
            lift += force;
            torque += lever.Cross(Vector3.Up * force);
        }
        return (lift, torque);
    }

    private float ObserveProbe(int index, Vector4 probe, Vector3 point, float height, float blend, float inverseDelta)
    {
        if (probe.Z == _bowProbeZ)
        {
            float rise = _hasWaveHistory ? (height - _waveHistory[index].Height) * inverseDelta : 0f;
            _bowImpact.Observe(probe, point, height, rise, inverseDelta);
        }
        return ObserveWaveLead(index, height, blend, inverseDelta);
    }

    private static Vector3 SpinForWaterDrag(Vector3 spin, Vector3 rollAxis) =>
        spin * PitchDragGain + rollAxis * (spin.Dot(rollAxis) * (RollDragGain - PitchDragGain));

    private float AdvanceWavePreview(Transform3D pose, Func<Vector2, float> surfaceHeight, float delta, bool observe)
    {
        if (!_hasWaveHistory) return 0f;
        if (!observe)
        {
            ResetWavePrediction();
            return 0f;
        }
        float blend = 1f - Mathf.Exp(-delta / WaveLeadFilterSeconds);
        _preview.Advance(pose, surfaceHeight, _waveHistory, delta, blend);
        return blend;
    }

    private float ObserveWaveLead(int index, float height, float blend, float inverseDelta)
    {
        ref var sample = ref _waveHistory[index];
        if (!_hasWaveHistory)
        {
            sample = (height, 0f);
            return 0f;
        }
        float rise = (height - sample.Height) * inverseDelta;
        // A discontinuity in the source is a height change with no reliable wave velocity.
        float target = Mathf.Abs(rise) <= BoatWavePreview.MaximumContinuousRiseRate
            ? Mathf.Clamp(rise * WaveLeadSeconds, -MaximumWaveLeadMeters, MaximumWaveLeadMeters) : 0f;
        sample = (height, Mathf.Lerp(sample.Lead, target, blend));
        return Mathf.Clamp(sample.Lead + _preview.LeadAt(index), -MaximumWaveLeadMeters, MaximumWaveLeadMeters);
    }

    private float ProbeLift(Vector4 probe, float depth, float lead, float verticalSpeed)
    {
        float draft = -probe.Y;
        float immersion = depth / draft;
        float contact = Mathf.Min(1f, immersion);
        float damping = VerticalDragSeconds * contact + ReserveDragSeconds * Mathf.Clamp(immersion - 1f, 0f, 1f);
        // Fade the advance out at touchdown. The real waterline still sets wet contact and drag.
        float loadDepth = Mathf.Clamp(depth + lead * contact * contact, 0f, LiftLimitHeight + draft);
        float reserve = Mathf.Max(0f, loadDepth - draft);
        return _pressurePerMeter * probe.W * Mathf.Max(0f, loadDepth + ReserveLiftGain * reserve - verticalSpeed * damping);
    }
}
