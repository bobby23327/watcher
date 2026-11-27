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
    private const float SurfaceVelocityFilterSeconds = 0.045f;
    private const float WaveLeadSeconds = 0.17f;
    private const float WaveLeadFilterSeconds = 0.13f;
    private const float MaximumWaveLeadMeters = 0.30f;
    private const float MaximumWaterStepMeters = 0.30f;

    private readonly Vector4[] _probes;
    private readonly float[] _heights;
    private readonly float[] _riseRates;
    private readonly float[] _localLeads;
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
        _heights = new float[probes.Length];
        _riseRates = new float[probes.Length];
        _localLeads = new float[probes.Length];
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
        _bowImpact.Begin(delta);
        if (sharedHeight is float level)
        {
            if (!float.IsFinite(level)) throw new InvalidOperationException("Flotation requires a finite water height.");
            if (_hasWaveHistory) ResetWavePrediction();
        }
        else ObserveSurface(pose, surfaceHeight, delta);
        var (lift, torque) = EvaluateProbes(pose, velocity.Y, spin, sharedHeight);
        if (sharedHeight.HasValue) return (Vector3.Up * lift, torque);
        var (impactLift, impactMoment) = _bowImpact.Resolve(pose, CenterOfMass, delta);
        return (Vector3.Up * (lift + impactLift), torque + impactMoment);
    }

    private (float Lift, Vector3 Torque) EvaluateProbes(Transform3D pose, float verticalSpeed, Vector3 spin,
        float? sharedHeight)
    {
        float lift = 0f;
        Vector3 torque = Vector3.Zero;
        Vector3 center = pose.Basis * CenterOfMass;
        var wetSpin = SpinForWaterDrag(spin, pose.Basis.Z);
        float bowFace = _preview.ApproachingBowFace;
        for (int i = 0; i < _probes.Length; i++)
        {
            var probe = _probes[i];
            var offset = pose.Basis * new Vector3(probe.X, probe.Y, probe.Z);
            var point = pose.Origin + offset;
            float height = sharedHeight ?? _heights[i];
            float rise = sharedHeight.HasValue ? 0f : _riseRates[i] * bowFace;
            float depth = height - point.Y;
            if (depth <= 0f) continue;
            // Vertical forces act through the submerged column's center, relative to the rigid body's center of mass.
            float submerged = Mathf.Min(depth, LiftLimitHeight - probe.Y);
            var lever = offset + pose.Basis.Y * (submerged * 0.5f) - center;
            float lead = sharedHeight.HasValue ? 0f : WaveLead(i, bowFace);
            float force = ProbeLift(probe, depth, lead, verticalSpeed + wetSpin.Cross(lever).Y - rise);
            lift += force;
            torque += lever.Cross(Vector3.Up * force);
        }
        return (lift, torque);
    }

    private float WaveLead(int index, float bowFace)
    {
        float spatial = _preview.LeadAt(index);
        float ordinary = Mathf.Clamp(_localLeads[index] + spatial, -MaximumWaveLeadMeters, MaximumWaveLeadMeters);
        // Fade the temporal lead as drag starts tracking the same water velocity.
        return Mathf.Lerp(ordinary, spatial, bowFace);
    }

    private void ObserveSurface(Transform3D pose, Func<Vector2, float> surfaceHeight, float delta)
    {
        float inverseDelta = 1f / delta;
        float blend = 1f - Mathf.Exp(-delta / SurfaceVelocityFilterSeconds);
        float leadBlend = 1f - Mathf.Exp(-delta / WaveLeadFilterSeconds);
        const float limit = BoatWavePreview.MaximumContinuousRiseRate;
        float maximumStep = Mathf.Max(MaximumWaterStepMeters, limit * delta);
        for (int i = 0; i < _probes.Length; i++)
        {
            var probe = _probes[i];
            var point = pose * new Vector3(probe.X, probe.Y, probe.Z);
            float height = surfaceHeight(new(point.X, point.Z));
            if (!float.IsFinite(height)) throw new InvalidOperationException("Flotation requires a finite water height.");
            float step = height - _heights[i];
            float rise = _hasWaveHistory ? step * inverseDelta : 0f;
            if (probe.Z == _bowProbeZ) _bowImpact.Observe(probe, point, height, rise, inverseDelta);
            // The moving probe includes both wave travel and the hull's advance into the slope.
            _riseRates[i] = _hasWaveHistory && Mathf.Abs(step) <= maximumStep
                ? Mathf.Lerp(_riseRates[i], Mathf.Clamp(rise, -limit, limit), blend) : 0f;
            float target = Mathf.Abs(rise) <= limit
                ? Mathf.Clamp(rise * WaveLeadSeconds, -MaximumWaveLeadMeters, MaximumWaveLeadMeters) : 0f;
            _localLeads[i] = _hasWaveHistory ? Mathf.Lerp(_localLeads[i], target, leadBlend) : 0f;
            _heights[i] = height;
        }
        _preview.Advance(pose, surfaceHeight, _heights, delta);
        _hasWaveHistory = true;
    }

    private static Vector3 SpinForWaterDrag(Vector3 spin, Vector3 rollAxis) =>
        spin * PitchDragGain + rollAxis * (spin.Dot(rollAxis) * (RollDragGain - PitchDragGain));

    private float ProbeLift(Vector4 probe, float depth, float lead, float relativeVerticalSpeed)
    {
        float draft = -probe.Y;
        float immersion = depth / draft;
        float contact = Mathf.Min(1f, immersion);
        float damping = VerticalDragSeconds * contact + ReserveDragSeconds * Mathf.Clamp(immersion - 1f, 0f, 1f);
        // Fade the advance out at touchdown. The real waterline still sets wet contact and drag.
        float loadDepth = Mathf.Clamp(depth + lead * contact * contact, 0f, LiftLimitHeight + draft);
        float reserve = Mathf.Max(0f, loadDepth - draft);
        return _pressurePerMeter * probe.W * Mathf.Max(0f, loadDepth + ReserveLiftGain * reserve - relativeVerticalSpeed * damping);
    }
}
