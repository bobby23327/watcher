using Godot;
using System;

internal sealed class BridgeAerodynamics(int bays)
{
    internal readonly record struct AnchorMotion(float Sway, float Heave, float Roll);
    private const int FirstBearing = 1;
    private const int FirstFreeAnchor = FirstBearing + 1;
    private const float ResponseStep = 1f / 90f;
    private const float DragTravel = 0.39f;
    private const float DragRoll = 0.060f;
    private const float SwayTravel = 0.20f;
    private const float HeaveTravel = 0.22f;
    private const float RollTravel = 0.034f;
    internal const float MaxSway = 0.74f;
    internal const float MaxHeave = 0.32f;
    private const float SwayFrequency = 0.34f;
    private const float HeaveFrequency = 0.43f;
    private const float WaveCyclesAlongSpan = 0.63f;
    private const float FullCrosswindExposure = 0.42f;
    private const float LongitudinalHeave = 0.82f;
    private const float GustGain = 0.60f;
    private const float WakeRoll = 0.014f;
    private const float WakeOnset = 12f;
    private const float WakeFullSpeed = 16f;
    private const float WakeCyclesAlongSpan = 2.8f;
    private const float WakeFrequency = 1.9f;
    private static readonly Vector3 Spring = new(14f, 18f, 26f);
    private static readonly Vector3 Damping = new(3.2f, 4.0f, 5.6f);
    private static readonly Vector3 Link = new(18f, 24f, 20f);
    private readonly Vector3[] _pose = new Vector3[bays + 1];
    private readonly Vector3[] _rate = new Vector3[bays + 1];
    private readonly Vector3[] _target = new Vector3[bays + 1];
    private double _phase;
    private bool SingleSuspendedBay => bays == BridgeMotion.MinimumBays;
    private int LastBearing => SingleSuspendedBay ? bays : bays - 1;

    internal float Time { get; private set; }
    internal float Phase => (float)_phase;
    internal float SwaySpeed { get; private set; }
    internal Vector3 Airflow { get; private set; }
    internal AnchorMotion MidpointPose => Pose(FirstFreeAnchor);
    internal AnchorMotion Pose(int anchor)
    {
        var pose = _pose[anchor];
        return new AnchorMotion(MaxSway * MathF.Tanh(pose.X / MaxSway), MaxHeave * MathF.Tanh(pose.Y / MaxHeave), pose.Z);
    }

    internal void Advance(float elapsed, HorizontalWind wind, Transform3D frame, Vector3 across, Vector3[] rest)
    {
        if (elapsed <= 0f) return;
        Time += elapsed;
        var velocity = new Vector3(wind.Velocity.X, 0f, wind.Velocity.Y);
        var local = frame.Basis.Inverse() * velocity;
        Airflow = Airflow.Lerp(local, 1f - Mathf.Exp(-elapsed * 6f));
        _phase += elapsed * (0.9 + Airflow.Length() * 0.68);
        var worldAcross = (frame.Basis * across).Normalized();
        float crosswind = velocity.Dot(worldAcross);
        for (int i = FirstFreeAnchor; i < LastBearing; i++)
        {
            var anchor = SingleSuspendedBay ? rest[FirstBearing].Lerp(rest[FirstFreeAnchor], 0.5f) : rest[i];
            _target[i] = Excitation(wind, frame * anchor, crosswind, (float)(i - FirstBearing) / (LastBearing - FirstBearing));
        }
        int steps = Mathf.CeilToInt(elapsed / ResponseStep);
        for (int i = 0; i < steps; i++) Integrate(elapsed / steps);
        SwaySpeed = Mathf.Abs(_rate[Math.Max(FirstFreeAnchor, bays / 2)].X);
    }

    private Vector3 Excitation(HorizontalWind wind, Vector3 position, float crosswind, float progress)
    {
        // Shared coastal gust fronts are sampled in advected world space so a gust reaches each anchor at a different time.
        float gust = wind.GustAt(position, Time);
        float windRatio = Mathf.Min(wind.Speed / HorizontalWind.GaleSpeed, 1.6f);
        float windPressure = windRatio * windRatio * (1f + GustGain * gust);
        float crossRatio = wind.Speed > 0f ? Mathf.Clamp(crosswind / wind.Speed, -1f, 1f) : 0f;
        float drag = windPressure * crossRatio * Mathf.Abs(crossRatio);
        float exposure = Mathf.SmoothStep(0f, FullCrosswindExposure, Mathf.Abs(crossRatio));
        float crossPulse = windPressure * exposure * SpanWave(SwayFrequency, progress);
        float lift = windPressure * Mathf.Lerp(LongitudinalHeave, 1f, Mathf.Abs(crossRatio));
        float wake = Mathf.Sin(Mathf.Tau * (Time * WakeFrequency + progress * WakeCyclesAlongSpan));
        float flutter = Mathf.SmoothStep(WakeOnset, WakeFullSpeed, Mathf.Abs(crosswind));
        float edge = Mathf.Sin(Mathf.Pi * progress);
        return edge * new Vector3(DragTravel * drag + SwayTravel * crossPulse,
            HeaveTravel * lift * SpanWave(HeaveFrequency, progress),
            -DragRoll * drag - RollTravel * crossPulse + WakeRoll * flutter * wake);
    }

    private float SpanWave(float frequency, float progress) =>
        Mathf.Sin(Mathf.Tau * (Time * frequency - progress * WaveCyclesAlongSpan));

    private void Integrate(float step)
    {
        for (int i = FirstFreeAnchor; i < LastBearing; i++)
        {
            var shape = _pose[i];
            var bend = _pose[i - 1] + _pose[i + 1] - 2f * shape;
            _rate[i] += step * (Spring * (_target[i] - shape) + Link * bend - Damping * _rate[i]);
        }
        for (int i = FirstFreeAnchor; i < LastBearing; i++)
            _pose[i] += _rate[i] * step;
    }
}
