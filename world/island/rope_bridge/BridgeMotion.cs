using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class BridgeMotion : RefCounted
{
    internal const int MinimumBays = 3;
    private const int IntervalsInSingleFreeBay = 2;
    private const float MaxSolverStep = 1f / 180f;
    private const float RiderMass = 70f;
    private const float PulseSeconds = 0.10f;
    private const float DampingRatio = 0.30f;
    private const float VerticalMass = 54f;
    private const float VerticalRestoring = 2050f;
    private const float VerticalCoupling = 1300f;
    private const float TorsionalInertia = 20f;
    private const float TorsionalRestoring = 1250f;
    private const float TorsionalCoupling = 575f;
    internal const float MaxDepression = 0.38f;
    private const float MaxRoll = 8f * Mathf.Pi / 180f;
    private const float WeightResponse = 1.9f;
    private static readonly Vector2 Inertia = new(VerticalMass, TorsionalInertia);
    private static readonly Vector2 Restoring = new(VerticalRestoring, TorsionalRestoring);
    private static readonly Vector2 Coupling = new(VerticalCoupling, TorsionalCoupling);
    private static readonly Vector2 Damping = 2f * DampingRatio *
        new Vector2(Mathf.Sqrt(VerticalMass * VerticalRestoring), Mathf.Sqrt(TorsionalInertia * TorsionalRestoring));

    private readonly record struct Pulse(float Progress, Vector2 Momentum, float Age);
    private readonly List<Pulse> _pulses = new();
    private Vector2[] _displacement = [];
    private Vector2[] _velocity = [];
    private Vector2[] _weight = [];
    private Vector2[] _force = [];
    private Vector3 _origin;
    private Vector3 _destination;
    private float _sag;
    private double _catenaryCurvature;
    private float _landingFraction;
    private int _landingIntervals;
    private bool _hasRider;
    private int LastNode => _displacement.Length - 1;
    public Vector3 Horizontal { get; private set; }
    public Vector3 Across { get; private set; }
    public float HorizontalLength { get; private set; }
    public float RiderLoad { get; private set; }

    public void Configure(Vector3 origin, Vector3 destination, float sag, float width, int bays)
    {
        var run = new Vector3(destination.X - origin.X, 0, destination.Z - origin.Z);
        float length = run.Length();
        if (!origin.IsFinite() || !destination.IsFinite() || !float.IsFinite(length) || length <= CoastalRopeBridge.MinSpan)
            throw new ArgumentException("Suspension bridge anchors need a finite horizontal span over two metres.");
        if (!float.IsFinite(sag) || sag <= 0f) throw new ArgumentOutOfRangeException(nameof(sag));
        if (!float.IsFinite(width) || width <= 0f) throw new ArgumentOutOfRangeException(nameof(width));
        if (bays < MinimumBays) throw new ArgumentOutOfRangeException(nameof(bays));
        _origin = origin;
        _destination = destination;
        _sag = sag;
        _landingFraction = 1f / bays;
        HorizontalLength = length;
        Horizontal = run / HorizontalLength;
        Across = Vector3.Up.Cross(Horizontal);
        _catenaryCurvature = CatenaryCurvature(sag, HorizontalLength * (1f - 2f * _landingFraction));
        ResetSolver(bays);
    }

    private void ResetSolver(int bays)
    {
        // A one-bay span still needs a movable midpoint between its two fixed shore bearings.
        _landingIntervals = bays == MinimumBays ? IntervalsInSingleFreeBay : 1;
        int nodes = checked(bays * _landingIntervals + 1);
        _displacement = new Vector2[nodes];
        _velocity = new Vector2[nodes];
        _weight = new Vector2[nodes];
        _force = new Vector2[nodes];
        _pulses.Clear();
        RiderLoad = 0f;
        _hasRider = false;
    }

    internal void BeginLoads()
    {
        _hasRider = false;
        Array.Clear(_weight);
    }

    internal void AddRider(float progress, float offset, float gravity)
    {
        _hasRider = true;
        Scatter(_weight, progress, DownwardLoad(RiderMass * gravity, offset));
    }

    internal void AddImpulse(float progress, float offset, float equivalentSpeed)
    {
        _pulses.Add(new Pulse(progress, DownwardLoad(RiderMass * equivalentSpeed, offset), 0f));
    }

    private static Vector2 DownwardLoad(float force, float offset) => new(-force, -force * offset);

    private void Scatter(Vector2[] loads, float progress, Vector2 load)
    {
        // The quadratic weights sum to one and have a continuous slope as the foot crosses nodes.
        float position = progress * LastNode;
        int nearest = Mathf.RoundToInt(position);
        float fraction = position - nearest;
        for (int i = -1; i <= 1; i++)
        {
            int node = nearest + i;
            if (node <= _landingIntervals || node >= LastNode - _landingIntervals) continue;
            float distance = Mathf.Abs(fraction - i);
            float edge = 1.5f - distance;
            float weight = i == 0 ? 0.75f - distance * distance : 0.5f * edge * edge;
            loads[node] += load * weight;
        }
    }

    internal void Tick(float delta)
    {
        RiderLoad = Mathf.MoveToward(RiderLoad, _hasRider ? 1f : 0f, delta * WeightResponse);
        int steps = Mathf.CeilToInt(delta / MaxSolverStep);
        for (int i = 0; i < steps; i++) Integrate(delta / steps);
    }

    private void Integrate(float step)
    {
        Array.Copy(_weight, _force, _weight.Length);
        ApplyPulses(step);
        for (int i = _landingIntervals + 1; i < LastNode - _landingIntervals; i++)
        {
            var bend = _displacement[i];
            var neighbours = _displacement[i - 1] + _displacement[i + 1] - 2f * bend;
            var force = _force[i] + Coupling * neighbours - Restoring * bend - Damping * _velocity[i];
            _velocity[i] += (force / Inertia) * step;
        }
        for (int i = _landingIntervals + 1; i < LastNode - _landingIntervals; i++)
            _displacement[i] += _velocity[i] * step;
    }

    private void ApplyPulses(float step)
    {
        for (int i = _pulses.Count - 1; i >= 0; i--)
        {
            var pulse = _pulses[i];
            float end = Mathf.Min(pulse.Age + step, PulseSeconds);
            float fraction = IntegratedPulse(end / PulseSeconds) - IntegratedPulse(pulse.Age / PulseSeconds);
            Scatter(_force, pulse.Progress, pulse.Momentum * (fraction / step));
            if (end == PulseSeconds) _pulses.RemoveAt(i);
            else _pulses[i] = pulse with { Age = end };
        }
    }

    private static float IntegratedPulse(float time) => time - Mathf.Sin(Mathf.Tau * time) / Mathf.Tau;

    private static double CatenaryCurvature(float sag, float length)
    {
        const int searchSteps = 28;
        const float maxCurvature = 80f;
        double riseOverHalfSpan = 2.0 * sag / length;
        double lower = 0, upper = Math.Min(maxCurvature, 2 * riseOverHalfSpan);
        for (int i = 0; i < searchSteps; i++)
        {
            double mid = (lower + upper) * 0.5;
            double halfRise = Math.Sinh(mid * 0.5);
            if (2 * halfRise * halfRise / mid > riseOverHalfSpan) upper = mid;
            else lower = mid;
        }
        return (lower + upper) * 0.5;
    }

    private float SuspendedProgress(float progress) =>
        Mathf.Clamp((progress - _landingFraction) / (1f - 2f * _landingFraction), 0f, 1f);

    public Vector3 RestingPoint(float progress)
    {
        // The fixed bearing bays cover each rock lip while the capsule straddles timber and stone.
        float span = 2f * SuspendedProgress(progress) - 1f;
        double half = _catenaryCurvature * 0.5;
        double drop = Math.Sinh(half * span) / Math.Sinh(half);
        return _origin.Lerp(_destination, progress) - Vector3.Up * (_sag * (float)(1 - drop * drop));
    }

    internal float HeightOffset(float progress) => SoftLimit(Sample(_displacement, progress).X, MaxDepression);

    internal float BankAngle(float progress, float windRoll) =>
        SoftLimit(Sample(_displacement, progress).Y + windRoll, MaxRoll);

    private Vector2 Sample(Vector2[] nodes, float progress)
    {
        float position = progress * LastNode;
        int lower = Mathf.FloorToInt(position);
        return nodes[lower].Lerp(nodes[Math.Min(lower + 1, LastNode)], position - lower);
    }

    internal float LongitudinalProgress(Vector3 localPoint) => (localPoint - _origin).Dot(Horizontal) / HorizontalLength;

    internal (float Progress, float Speed) PeakStrain(float halfWidth)
    {
        float fastest = 0f;
        int node = 0;
        for (int i = _landingIntervals + 1; i < LastNode - _landingIntervals; i++)
        {
            float speed = LimitedSpeed(_displacement[i].X, _velocity[i].X, MaxDepression)
                + halfWidth * LimitedSpeed(_displacement[i].Y, _velocity[i].Y, MaxRoll);
            if (speed <= fastest) continue;
            (node, fastest) = (i, speed);
        }
        return ((float)node / LastNode, fastest);
    }

    private static float SoftLimit(float value, float limit) => limit * MathF.Tanh(value / limit);

    private static float LimitedSpeed(float value, float rate, float limit)
    {
        float normalized = MathF.Tanh(value / limit);
        return Mathf.Abs(rate) * (1f - normalized * normalized);
    }
}
