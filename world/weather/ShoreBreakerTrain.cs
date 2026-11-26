using Godot;
using System;
using System.Collections.Generic;

internal sealed class ShoreBreakerTrain
{
    private const float SeawardReachM = 42f;
    private const float ApproachStartM = 58f;
    private const float CrestPeakDistanceM = 4.0f;
    private const float IncomingAmplitudeM = 1.28f;
    private const float DeepShoulderHarmonic = 0.025f;
    private const float PreBreakHarmonic = 0.14f;
    private const float ApproachSpeedMps = 6.4f;
    private const float AccelerationStartM = 8f;
    private const float AccelerationLengthM = 11f;
    private const float InlandReachM = 12f;
    private const float RefractionLengthM = 5f;
    private const float OuterSpeedMps = 4.2f;
    private const float InnerSpeedMps = 2.65f;
    internal const float GroupPeriodS = 17.6f;
    private const float ShoalingAmplitudeM = 1.42f;
    private const float DepthLimitedAmplitude = 0.78f;
    private const float UprushDepthM = 0.62f;
    private const float MaxSurfDepthM = 6f;
    private const float FullShoalingDepthM = 1.6f;
    private const float CrestHarmonic = 0.34f;
    private const float CrestSkewRad = 0.88f;
    private const float InnerBendReachM = 6f;
    private const float InnerBendRadians = 0.36f;
    private const float IncidentFanRadians = 0.35f;
    private static readonly float ApproachTravelS = TravelTime(ApproachStartM);
    private static readonly float PeakTravelS = TravelTime(CrestPeakDistanceM);
    private readonly List<Cell> _cells = new();
    internal ShoreBreakerChart Chart { get; private set; }
    internal readonly record struct Cell(int Index, float RestDepth, float TravelS, float AlongshorePhase,
        float Exposure, float Approach, float Growth, float Distance, float Grade, Vector2 Seaward, Vector4 Breakup, ShoreWaveSequence.Support Support);
    private readonly Dictionary<Vector2I, ShoreWaveSequence.Patch> _patches = new();

    internal void Survey(CoastalBathymetry bed, float rise, WaveBarrierSegments barriers)
    {
        _cells.Clear();
        _patches.Clear();
        using var noise = new FastNoiseLite { Seed = 13729, Frequency = 0.105f,
            NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, FractalType = FastNoiseLite.FractalTypeEnum.None };
        for (int row = 0; row < WaveParticlesField.GridSize; row++)
        for (int column = 0; column < WaveParticlesField.GridSize; column++)
        {
            var point = WaveParticlesField.CellCenter(column, row);
            if (!bed.Bounds.HasPoint(point)) continue;
            var (distance, depth, rock) = bed.ShoreProfile(point, rise);
            if (distance < -InlandReachM - WaveParticlesField.CellMeters || distance > ApproachStartM + WaveParticlesField.CellMeters) continue;
            AddSurveyCell(row * WaveParticlesField.GridSize + column, point, distance, depth, rock, rise, bed, barriers, noise);
        }
        Chart = new ShoreBreakerChart(_cells, _patches);
    }

    private void AddSurveyCell(int index, Vector2 point, float distance, float depth, float rock, float rise,
        CoastalBathymetry bed, WaveBarrierSegments barriers, FastNoiseLite noise)
    {
        Vector2 slope = bed.DepthGradient(point, rise), normal = bed.ShoreNormal(point);
        var foot = point - normal * distance;
        var support = ShoreWaveSequence.AtShore(foot);
        AddPatchSites(support);
        float edge = WaveParticlesField.HalfDomainM - Mathf.Max(Mathf.Abs(point.X), Mathf.Abs(point.Y));
        float fade = Mathf.SmoothStep(WaveParticlesField.CellMeters, WaveParticlesField.EdgeFadeM, edge);
        float surf = (1 - Mathf.SmoothStep(0.20f, 0.75f, rock)) * (1 - Mathf.SmoothStep(0.72f, 1.1f, slope.Length())) * Reach(distance);
        float approach = IncomingExposure(bed, barriers, point, foot, normal, distance, rise);
        if (barriers != WaveBarrierSegments.Empty)
        {
            if (surf > 0) surf *= OpenApproach(point, slope.Normalized(), barriers);
            if (approach > 0) approach *= OpenApproach(point, normal, barriers);
        }
        var texturePoint = point - normal * Mathf.Max(0, distance - AccelerationStartM);
        float travel = TravelTime(distance);
        float growth = 1 - Mathf.SmoothStep(PeakTravelS, ApproachTravelS, travel);
        _cells.Add(new(index, depth, travel, CrestBend(point, distance), surf * fade, approach * fade, growth,
            distance, slope.Length(), normal, BreakupAt(noise, texturePoint, Mathf.Min(distance, AccelerationStartM), slope.Normalized()), support));
    }

    private static float IncomingExposure(CoastalBathymetry bed, WaveBarrierSegments barriers, Vector2 point, Vector2 foot,
        Vector2 seaward, float distance, float rise)
    {
        if (distance <= 0 || distance >= ApproachStartM || seaward == Vector2.Zero) return 0;
        // Follow the receiving beach. A steep submerged shelf can carry swell long before the water can break.
        Vector2 landing = foot + seaward * 1.5f;
        var shore = bed.ShoreProfile(landing, rise);
        float shoreError = Mathf.Abs(bed.ShoreProfile(foot, rise).Distance);
        float open = (1 - Mathf.SmoothStep(1.0f, 3.0f, shoreError)) * (1 - Mathf.SmoothStep(0.20f, 0.65f, shore.Rock));
        open *= 1 - Mathf.SmoothStep(0.50f, 0.95f, bed.DepthGradient(landing, rise).Length());
        if (open <= 0 || (barriers != WaveBarrierSegments.Empty && barriers.TryHit(point, landing, out _))) return 0;
        return open;
    }

    private void AddPatchSites(ShoreWaveSequence.Support support)
    {
        for (int i = 0; i < 4; i++)
        {
            var site = support.Site(i);
            if (!_patches.ContainsKey(site)) _patches.Add(site, ShoreWaveSequence.ForSite(site));
        }
    }

    private static Vector4 BreakupAt(FastNoiseLite noise, Vector2 point, float distance, Vector2 seaward)
    {
        // Pull the sampling footprint inland with the wave so a gap survives the trip across the bar.
        Vector2 p = point - seaward * Mathf.Clamp(distance, -3, 9) * 0.55f;
        return new(noise.GetNoise2D(p.X * 0.65f, p.Y * 0.65f), noise.GetNoise2D(p.X * 0.65f + 87, p.Y * 0.65f - 43),
            noise.GetNoise2D(p.X, p.Y + 57), noise.GetNoise2D(p.X - 129, p.Y));
    }

    private static float CrestBend(Vector2 point, float distance)
    {
        float outer = 0.68f * Mathf.Sin(point.Dot(new Vector2(0.095f, 0.046f)))
            + 0.32f * Mathf.Sin(point.Dot(new Vector2(-0.064f, 0.112f)));
        float inner = Mathf.Sin(point.Dot(new Vector2(0.38f, 0.18f)) + 1.3f * outer);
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
        float outer = Mathf.Max(0, distance - AccelerationStartM);
        float acceleration = outer - AccelerationLengthM * (1 - Mathf.Exp(-outer / AccelerationLengthM));
        return distance / OuterSpeedMps + shoal * (1 / InnerSpeedMps - 1 / OuterSpeedMps)
            + acceleration * (1 / ApproachSpeedMps - 1 / OuterSpeedMps);
    }

    internal static ShoreWaveSequence.Sample Phase(in Cell cell, ShoreWaveSequence.Patch patch, double seconds)
    {
        float group = Mathf.Cos((float)(Math.Tau * ((seconds + 1.5 * cell.TravelS) % GroupPeriodS) / GroupPeriodS) + patch.Start * Mathf.Tau + cell.AlongshorePhase);
        float cycles = (float)((seconds + cell.TravelS) / patch.PeriodS) + patch.Start + (cell.AlongshorePhase + 0.32f * group) / Mathf.Tau;
        return ShoreWaveSequence.At(cycles, group, cell.Breakup, patch.Seed);
    }

    internal static float IncidentGain(Cell cell, Vector2 heading) => heading == Vector2.Zero ? 1f :
        Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(-0.55f, 0.55f, -heading.Dot(cell.Seaward)));

    internal void AddTo(float[] heights, double seconds, float tideLevel, float forcing, Vector2 heading)
    {
        if (forcing <= 0) return;
        foreach (var cell in _cells)
        {
            float depth = tideLevel + cell.RestDepth;
            if ((cell.Exposure <= 0 && cell.Approach <= 0) || depth <= -UprushDepthM) continue;
            float surf = cell.Exposure * (1 - Mathf.SmoothStep(FullShoalingDepthM, MaxSurfDepthM, depth));
            float spilling = surf * Mathf.Min(ShoalingAmplitudeM * forcing, DepthLimitedAmplitude * (depth + UprushDepthM));
            float incoming = cell.Approach * (1 - surf) * Mathf.SmoothStep(0.45f, 2.5f, depth) *
                IncomingAmplitudeM * Mathf.Min(forcing, 1.8f);
            float amplitude = incoming + spilling;
            if (amplitude <= 0) continue;
            float shoulder = Mathf.Lerp(DeepShoulderHarmonic, PreBreakHarmonic, cell.Growth);
            float harmonic = Mathf.Lerp(shoulder, CrestHarmonic, spilling / amplitude);
            heights[cell.Index] += cell.Growth * amplitude * IncidentGain(cell, heading) * PacketHeight(cell, seconds, harmonic);
        }
    }

    private float PacketHeight(in Cell cell, double seconds, float harmonic)
    {
        float height = 0;
        for (int i = 0; i < 4; i++)
        {
            var site = cell.Support.Site(i);
            float support = cell.Support.Weight(site);
            if (support <= 0) continue;
            var wave = Phase(cell, _patches[site], seconds);
            float crest = Mathf.Tau * (wave.Cycles - Mathf.Floor(wave.Cycles));
            float profile = Mathf.Cos(crest) + harmonic * Mathf.Cos(2 * crest + CrestSkewRad);
            height += support * wave.Gain * Mathf.Lerp(0.64f, 1.16f, wave.Breaking) * profile;
        }
        return height;
    }
}
