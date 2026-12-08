using Godot;
using System;

internal sealed class BoatBuoyancy
{
    internal const float SeawaterDensity = 1025f;
    private const float LitersPerCubicMeter = 1_000f;
    private const float CenterOfMassHeight = -0.19f;
    // The pump well is above the cockpit sole. Its water collects below it in the keel compartment.
    private static readonly Vector3 BilgeCenterOfMass = new(0.17f, -0.24f, 3.115f);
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
    private const float RightingStartUpDot = 0.25f;
    private const float RightingFullUpDot = -0.5f;
    private const float ReserveBuoyancyLeverMeters = 2.6f;
    private const float InvertedMinimumSine = 0.015f;

    private readonly Vector4[] _probes;
    private readonly BoatSurfaceSample[] _surface;
    private readonly BoatSurfaceSamples _stepSamples;
    private readonly float[] _riseRates;
    private readonly float[] _localLeads;
    private readonly BoatWavePreview _preview;
    private readonly BoatBowImpact _bowImpact = new();
    private readonly float _bowProbeZ;
    private readonly float _bowSternSpan;
    private readonly float _beamSpan;
    private readonly float _gravity;
    private readonly float _pressurePerMeter;
    private readonly float _baseYawInertia;
    private readonly Vector3 _baseCenterOfMass;
    private readonly float _waterplaneArea;
    private bool _hasWaveHistory;
    internal float BaseMass { get; }
    internal float Mass { get; private set; }
    internal Vector3 CenterOfMass { get; private set; }
    internal float YawInertia { get; private set; }
    internal Vector3 AddedInertia { get; private set; }
    internal float AddedDraft { get; private set; }
    internal float BowWaveLoad { get; private set; }
    internal float ForwardWaterSlope { get; private set; }
    internal float SideWaterSlope { get; private set; }
    internal BoatSlam Strike => _bowImpact.Strike;

    internal BoatBuoyancy(Vector4[] probes, float gravity)
    {
        ArgumentNullException.ThrowIfNull(probes);
        if (probes.Length == 0 || !float.IsFinite(gravity) || gravity <= 0f)
            throw new ArgumentException("The launch needs flotation probes and positive gravity.");
        var (volume, area, moment, yawMoment, bow) = MeasureHull(probes);
        _probes = probes;
        _surface = new BoatSurfaceSample[probes.Length];
        _stepSamples = new(2 * probes.Length + BoatWavePreview.MaximumExtraSamples);
        _riseRates = new float[probes.Length];
        _localLeads = new float[probes.Length];
        _gravity = gravity;
        _pressurePerMeter = SeawaterDensity * gravity;
        _waterplaneArea = area;
        Mass = BaseMass = volume * SeawaterDensity;
        CenterOfMass = _baseCenterOfMass = new(0f, CenterOfMassHeight, moment / volume);
        YawInertia = _baseYawInertia = SeawaterDensity * (yawMoment - moment * CenterOfMass.Z);
        _preview = new BoatWavePreview(probes, CenterOfMass.Z);
        _bowProbeZ = bow;
        (_bowSternSpan, _beamSpan) = MeasureSlopeSpans(probes, _baseCenterOfMass.Z);
    }

    private static (float BowSternSpan, float BeamSpan) MeasureSlopeSpans(Vector4[] probes, float centerZ)
    {
        float bowZ = 0f, sternZ = 0f, portX = 0f, starX = 0f;
        int bowN = 0, sternN = 0, portN = 0, starN = 0;
        foreach (var p in probes)
        {
            if (p.Z < centerZ) { bowZ += p.Z; bowN++; }
            else { sternZ += p.Z; sternN++; }
            if (p.X < 0f) { portX += p.X; portN++; }
            else if (p.X > 0f) { starX += p.X; starN++; }
        }
        float bowStern = bowN > 0 && sternN > 0 ? Mathf.Max(0.5f, (sternZ / sternN) - (bowZ / bowN)) : 4f;
        float beam = portN > 0 && starN > 0 ? Mathf.Max(0.5f, (starX / starN) - (portX / portN)) : 2f;
        return (bowStern, beam);
    }

    private static (float Volume, float Area, float Moment, float YawMoment, float Bow) MeasureHull(Vector4[] probes)
    {
        float volume = 0f, area = 0f, moment = 0f, yawMoment = 0f;
        float bow = float.PositiveInfinity;
        foreach (var probe in probes)
        {
            if (!probe.IsFinite() || probe.Y >= 0f || probe.W <= 0f)
                throw new ArgumentException("Flotation probes need a submerged base and a positive area.", nameof(probes));
            float displacement = -probe.Y * probe.W;
            volume += displacement;
            area += probe.W;
            moment += displacement * probe.Z;
            yawMoment += displacement * (probe.X * probe.X + probe.Z * probe.Z);
            bow = Mathf.Min(bow, probe.Z);
        }
        return (volume, area, moment, yawMoment, bow);
    }

    internal void SetBilgeWater(float liters)
    {
        float waterMass = liters * (SeawaterDensity / LitersPerCubicMeter);
        if (!float.IsFinite(waterMass) || waterMass < 0f) throw new ArgumentOutOfRangeException(nameof(liters));
        Mass = BaseMass + waterMass;
        CenterOfMass = _baseCenterOfMass.Lerp(BilgeCenterOfMass, waterMass / Mass);
        // Both the dry hull and the water move relative to the combined center of mass.
        float reducedMass = waterMass * (BaseMass / Mass);
        var offset = BilgeCenterOfMass - _baseCenterOfMass;
        var squares = offset * offset;
        AddedInertia = reducedMass * new Vector3(squares.Y + squares.Z, squares.X + squares.Z, squares.X + squares.Y);
        YawInertia = _baseYawInertia + AddedInertia.Y;
        AddedDraft = liters / (LitersPerCubicMeter * _waterplaneArea);
    }

    internal void ResetWavePrediction()
    {
        _hasWaveHistory = false;
        BowWaveLoad = 0f;
        ForwardWaterSlope = 0f;
        SideWaterSlope = 0f;
        _preview.Reset();
        _bowImpact.Reset();
    }

    internal (Vector3 Force, Vector3 Torque) Evaluate(Transform3D pose, Vector3 velocity, Vector3 spin,
        Func<Vector2, float> surfaceHeight, float? sharedHeight, float planingBlend, float planingPressure, float delta,
        bool measureBowWaveLoad)
    {
        _bowImpact.Begin(delta);
        if (sharedHeight is float level)
        {
            if (!float.IsFinite(level)) throw new InvalidOperationException("Flotation requires a finite water height.");
            if (_hasWaveHistory) ResetWavePrediction();
        }
        else ObserveSurface(pose, surfaceHeight, planingBlend, delta);
        var (lift, torque) = EvaluateProbes(pose, velocity.Y, spin, sharedHeight, planingPressure);
        torque += CapsizeRightingMoment(pose.Basis, lift);
        if (measureBowWaveLoad)
            BowWaveLoad = _preview.ApproachingBowFace * Mathf.Clamp(lift / (Mass * _gravity), 0f, 1f);
        if (sharedHeight.HasValue) return (Vector3.Up * lift, torque);
        var (impactLift, impactMoment) = _bowImpact.Resolve(pose, CenterOfMass, Mass, delta);
        return (Vector3.Up * (lift + impactLift), torque + impactMoment);
    }

    private Vector3 CapsizeRightingMoment(Basis basis, float lift)
    {
        if (basis.Y.Y >= RightingStartUpDot || lift <= 0f) return Vector3.Zero;
        float reserve = 1f - Mathf.SmoothStep(RightingFullUpDot, RightingStartUpDot, basis.Y.Y);
        var rightingAxis = basis.Y.Cross(Vector3.Up);
        float sine = rightingAxis.Length();
        // At exact inversion, choose a roll direction for the small imbalance of the buoyant wheelhouse.
        var direction = Mathf.IsZeroApprox(sine) ? basis.Z : rightingAxis / sine;
        float rightingForce = Mathf.Min(lift, Mass * _gravity) * reserve;
        return direction * (rightingForce * ReserveBuoyancyLeverMeters * Mathf.Max(sine, InvertedMinimumSine));
    }

    private (float Lift, Vector3 Torque) EvaluateProbes(Transform3D pose, float verticalSpeed, Vector3 spin,
        float? sharedHeight, float planingPressure)
    {
        float lift = 0f, planingLift = 0f;
        Vector3 torque = Vector3.Zero;
        Vector3 center = pose.Basis * CenterOfMass;
        var wetSpin = SpinForWaterDrag(spin, pose.Basis.Z);
        float bowFace = _preview.ApproachingBowFace;
        for (int i = 0; i < _probes.Length; i++)
        {
            var probe = _probes[i];
            var offset = pose.Basis * new Vector3(probe.X, probe.Y, probe.Z);
            var point = pose.Origin + offset;
            float height = sharedHeight ?? _surface[i].Height;
            float rise = sharedHeight.HasValue ? 0f : _riseRates[i] * bowFace;
            float depth = height - point.Y;
            if (depth <= 0f) continue;
            // Vertical forces act through the submerged column's center, relative to the rigid body's center of mass.
            float submerged = Mathf.Min(depth, LiftLimitHeight - probe.Y);
            var lever = offset + pose.Basis.Y * (submerged * 0.5f) - center;
            float lead = sharedHeight.HasValue ? 0f : WaveLead(i, bowFace);
            float force = ProbeLift(probe, depth, lead, verticalSpeed + wetSpin.Cross(lever).Y - rise);
            float dynamicLift = probe.Z >= _baseCenterOfMass.Z ? BoatPlaning.WetLift(planingPressure, probe.W, depth) : 0f;
            planingLift += dynamicLift;
            force += dynamicLift;
            lift += force;
            torque += lever.Cross(Vector3.Up * force);
        }
        return (lift, torque + BoatPlaning.PitchMoment(pose.Basis, spin, planingLift));
    }

    private float WaveLead(int index, float bowFace)
    {
        float spatial = _preview.LeadAt(index);
        float ordinary = Mathf.Clamp(_localLeads[index] + spatial, -MaximumWaveLeadMeters, MaximumWaveLeadMeters);
        // Fade the temporal lead as drag starts tracking the same water velocity.
        return Mathf.Lerp(ordinary, spatial, bowFace);
    }

    private void ObserveSurface(Transform3D pose, Func<Vector2, float> surfaceHeight, float planingBlend, float delta)
    {
        _stepSamples.Begin(surfaceHeight);
        var sampleHeight = _stepSamples.Sample;
        float inverseDelta = 1f / delta;
        float blend = 1f - Mathf.Exp(-delta / SurfaceVelocityFilterSeconds);
        float leadBlend = 1f - Mathf.Exp(-delta / WaveLeadFilterSeconds);
        float bowY = 0f, sternY = 0f, portY = 0f, starY = 0f;
        int bowN = 0, sternN = 0, portN = 0, starN = 0;
        for (int i = 0; i < _probes.Length; i++)
        {
            var probe = _probes[i];
            var point = pose * new Vector3(probe.X, probe.Y, probe.Z);
            var sample = BoatSurfaceSample.Read(new(point.X, point.Z), sampleHeight);
            float rise = 0f;
            bool continuous = _hasWaveHistory && sample.TryRiseSince(_surface[i], sampleHeight, delta, out rise);
            if (probe.Z == _bowProbeZ) _bowImpact.Observe(probe, point, sample.Height, continuous, inverseDelta);
            // The moving probe includes both wave travel and the hull's advance into the slope.
            _riseRates[i] = continuous ? Mathf.Lerp(_riseRates[i], rise, blend) : 0f;
            float target = continuous ? Mathf.Clamp(rise * WaveLeadSeconds, -MaximumWaveLeadMeters, MaximumWaveLeadMeters) : 0f;
            _localLeads[i] = _hasWaveHistory ? Mathf.Lerp(_localLeads[i], target, leadBlend) : 0f;
            _surface[i] = sample;
            if (probe.Z < _baseCenterOfMass.Z) { bowY += sample.Height; bowN++; }
            else { sternY += sample.Height; sternN++; }
            if (probe.X < 0f) { portY += sample.Height; portN++; }
            else if (probe.X > 0f) { starY += sample.Height; starN++; }
        }
        ForwardWaterSlope = bowN > 0 && sternN > 0 ? (bowY / bowN - sternY / sternN) / _bowSternSpan : 0f;
        SideWaterSlope = portN > 0 && starN > 0 ? (starY / starN - portY / portN) / _beamSpan : 0f;
        _preview.Advance(pose, sampleHeight, _surface, planingBlend, delta);
        _hasWaveHistory = true;
    }

    internal void RebaseWavePrediction(Vector2 shift)
    {
        if (!_hasWaveHistory) return;
        for (int i = 0; i < _surface.Length; i++) _surface[i] = _surface[i].Rebase(shift);
        _preview.Rebase(shift);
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
