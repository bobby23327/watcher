using Godot;
using System;
using System.Collections.Generic;

internal sealed class ShoreBreakerTrain
{
    private const float SeawardReachM = 24f;
    private const float InlandReachM = 12f;
    private const float RefractionLengthM = 5f;
    private const float OuterSpeedMps = 3.6f;
    private const float InnerSpeedMps = 2.15f;
    private const float WavePeriodS = 3.35f;
    private const float GroupPeriodS = 12.7f;
    private const float ShoalingAmplitudeM = 0.77f;
    private const float DepthLimitedAmplitude = 0.52f;
    private const float UprushDepthM = 0.27f;
    private const float MaxSurfDepthM = 6f;
    private const float FullShoalingDepthM = 1.6f;
    private const float CrestHarmonic = 0.25f;
    private const float CrestSkewRad = 0.8f;
    private const float InnerBendReachM = 6f;
    private const float InnerBendRadians = 0.82f;
    private const float IncidentFanRadians = 0.35f;
    private readonly List<Cell> _cells = new();
    private readonly record struct Cell(int Index, float RestDepth, float TravelS, float AlongshorePhase, float Exposure);

    internal void Survey(CoastalBathymetry bed, float rise, WaveBarrierSegments barriers)
    {
        _cells.Clear();
        for (int row = 0; row < WaveParticlesField.GridSize; row++)
        for (int column = 0; column < WaveParticlesField.GridSize; column++)
        {
            var point = WaveParticlesField.CellCenter(column, row);
            if (!bed.Bounds.HasPoint(point)) continue;
            var (distance, depth, rock) = bed.ShoreProfile(point, rise);
            float exposure = (1 - Mathf.SmoothStep(0.20f, 0.75f, rock)) * Reach(distance);
            float edge = WaveParticlesField.HalfDomainM - Mathf.Max(Mathf.Abs(point.X), Mathf.Abs(point.Y));
            exposure *= Mathf.SmoothStep(WaveParticlesField.CellMeters, WaveParticlesField.EdgeFadeM, edge);
            if (exposure <= 0) continue;
            if (barriers != WaveBarrierSegments.Empty)
                exposure *= OpenApproach(point, bed.DepthGradient(point, rise).Normalized(), barriers);
            if (exposure <= 0) continue;
            float bend = CrestBend(point, distance);
            _cells.Add(new(row * WaveParticlesField.GridSize + column, depth, TravelTime(distance), bend, exposure));
        }
    }

    private static float CrestBend(Vector2 point, float distance)
    {
        float outer = 0.68f * Mathf.Sin(point.Dot(new Vector2(0.095f, 0.046f)))
            + 0.32f * Mathf.Sin(point.Dot(new Vector2(-0.064f, 0.112f)));
        float inner = Mathf.Sin(point.Dot(new Vector2(0.78f, 0.36f)) + 1.3f * outer);
        return outer + inner * InnerBendRadians * (1 - Mathf.SmoothStep(0, InnerBendReachM, distance));
    }

    private static float OpenApproach(Vector2 point, Vector2 outward, WaveBarrierSegments barriers)
    {
        var reach = outward * SeawardReachM;
        float center = barriers.TryHit(point, point + reach, out _) ? 0 : 0.5f;
        float left = barriers.TryHit(point, point + reach.Rotated(-IncidentFanRadians), out _) ? 0 : 0.25f;
        float right = barriers.TryHit(point, point + reach.Rotated(IncidentFanRadians), out _) ? 0 : 0.25f;
        return left + center + right;
    }

    private static float Reach(float distance) =>
        Mathf.SmoothStep(-InlandReachM, -InlandReachM / 2, distance)
        * (1 - Mathf.SmoothStep(SeawardReachM / 2, SeawardReachM, distance));

    private static float TravelTime(float distance)
    {
        // Integrate reciprocal phase speed so successive crests shorten continuously as the bed shoals.
        float shoal = distance <= 0 ? distance : RefractionLengthM * (1 - Mathf.Exp(-distance / RefractionLengthM));
        return distance / OuterSpeedMps + shoal * (1 / InnerSpeedMps - 1 / OuterSpeedMps);
    }

    internal void AddTo(float[] heights, double seconds, float tideLevel, float forcing)
    {
        if (forcing <= 0) return;
        float phase = (float)(Math.Tau * (seconds % WavePeriodS) / WavePeriodS);
        float groupPhase = (float)(Math.Tau * (seconds % GroupPeriodS) / GroupPeriodS);
        foreach (var cell in _cells)
        {
            float depth = tideLevel + cell.RestDepth;
            if (depth <= -UprushDepthM || depth >= MaxSurfDepthM) continue;
            float travel = Mathf.Tau * cell.TravelS;
            float group = Mathf.Cos(groupPhase + 1.5f * travel / GroupPeriodS + cell.AlongshorePhase);
            float crest = phase + travel / WavePeriodS + cell.AlongshorePhase + 0.32f * group;
            // The second harmonic steepens the shoreward face. Both harmonics have zero mean.
            float profile = Mathf.Cos(crest) + CrestHarmonic * Mathf.Cos(2 * crest + CrestSkewRad);
            float shoal = 1 - Mathf.SmoothStep(FullShoalingDepthM, MaxSurfDepthM, depth);
            float amplitude = Mathf.Min(ShoalingAmplitudeM * forcing, DepthLimitedAmplitude * (depth + UprushDepthM));
            heights[cell.Index] += cell.Exposure * shoal * amplitude * (0.73f + 0.27f * group) * profile;
        }
    }
}
