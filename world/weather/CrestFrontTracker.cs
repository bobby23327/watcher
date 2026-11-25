using Godot;
using System;

internal readonly record struct CrestSegment(Vector2 Center, Vector2 Normal, float HalfLength, float Width,
    float Strength, float Bend, float Seed, float AdvanceSide)
{
    private const float YoungestRollingFraction = 0.72f;
    private const float MinimumRollingHalfLengthM = 0.52f;
    public const float MaximumRollingHalfLengthM = 3.4f;
    public Vector2 Tangent => new(-Normal.Y, Normal.X);

    public CrestSegment RollingTip()
    {
        // A parcel stops overturning once the lateral rupture has passed; its older whitewater remains in the transport field.
        float half = Mathf.Clamp(HalfLength * YoungestRollingFraction, MinimumRollingHalfLengthM, MaximumRollingHalfLengthM);
        half = Mathf.Min(half, HalfLength);
        float u = AdvanceSide * (1.0f - half / HalfLength);
        var tip = Center + Tangent * (u * HalfLength) + Normal * (Bend * u * u);
        var derivative = (Tangent + Normal * (2.0f * u * Bend / HalfLength)).Normalized();
        float ratio = half / HalfLength;
        return this with { Center = tip, Normal = new Vector2(derivative.Y, -derivative.X),
            HalfLength = half, Bend = Bend * ratio * ratio };
    }
}

internal sealed class CrestFrontTracker
{
    public const int Capacity = 32;
    public const float SurveyRadiusM = 55.0f;
    private const float SurveyPeriodS = 0.10f;
    private const int TrialSites = 88;
    private const int MaxBirthsPerSurvey = 4;
    private const float ProbeStepM = 1.20f;
    private const float ProbeGridSpanM = 0.8f;
    private const float MinimumBirthScore = 0.36f;
    private const float LostCrestDecayPerSecond = 2.2f;
    private const float MinimumWaterColumnM = 0.35f;
    private const float ShoalCompressionRelief = 0.026f;
    private static readonly Vector2 FairStormCrestSpeedMps = new(3.1f, 5.9f);
    private static readonly Vector2 SeedHeightInSeaScales = new(0.27f, 0.82f);
    private static readonly Vector2 SeedCompression = new(0.057f, 0.115f);
    private readonly Event[] _events = new Event[Capacity];
    private Vector2 _wind;
    private readonly float _steepness;
    private readonly CoastalBathymetry _bed;
    public float OffshoreRiseMeters { get; set; }
    public float MeanHeightAt(Vector2 point) => _bed.OffshoreRiseAt(point, OffshoreRiseMeters);
    private float _surveyClock = float.NegativeInfinity;
    private int _sequence;

    private struct Event
    {
        public Vector2 Origin, Normal, Velocity;
        public float Birth, Life, Energy, Seed, Side;
    }

    private readonly record struct Probe(float Score, Vector2 Normal);

    public CrestFrontTracker(Vector2 wind, float steepness, CoastalBathymetry bed)
    {
        if (!float.IsFinite(steepness) || steepness is < 0.0f or > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(steepness));
        SetWindHeading(wind);
        _steepness = steepness;
        _bed = bed ?? throw new ArgumentNullException(nameof(bed));
    }

    internal void SetWindHeading(Vector2 heading)
    {
        if (!heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        _wind = heading;
    }

    public void Reset()
    {
        Array.Clear(_events);
        _surveyClock = float.NegativeInfinity;
        _sequence = 0;
    }

    public void Survey(Vector2 eye, float clock, float waveScale, float storm, FftSea sea)
    {
        if (clock - _surveyClock < SurveyPeriodS)
            return;
        float elapsed = Mathf.Min(clock - _surveyClock, SurveyPeriodS * 2.0f);
        _surveyClock = clock;
        for (int i = 0; i < Capacity; i++)
            Track(ref _events[i], eye, clock, elapsed, waveScale, storm, sea);
        int births = 0;
        for (int i = 0; i < TrialSites && births < MaxBirthsPerSurvey; i++)
        {
            int slot = FreeSlot();
            if (slot < 0) break;
            Vector2 p = Candidate(eye, ++_sequence);
            Probe probe = ReadInstability(p, waveScale, storm, sea);
            if (probe.Score < MinimumBirthScore || Occupied(p))
                continue;
            _events[slot] = NewEvent(p, probe, clock, storm, _sequence);
            births++;
        }
    }

    private static Vector2 Candidate(Vector2 eye, int sequence)
    {
        // An R2 sequence revisits a patch with different sites. Every other probe samples the foreground.
        float across = (float)((sequence * 0.7548776662466927) % 1.0) * 2.0f - 1.0f;
        float along = (float)((sequence * 0.5698402909980532) % 1.0) * 2.0f - 1.0f;
        float reach = sequence % 2 == 0 ? SurveyRadiusM : SurveyRadiusM * 0.48f;
        return eye + new Vector2(across, along) * reach;
    }

    private Probe ReadInstability(Vector2 source, float waveScale, float storm, FftSea sea)
    {
        Vector3 wave = sea.SampleDisplacement(source, ProbeGridSpanM);
        float high = Mathf.SmoothStep(SeedHeightInSeaScales.X, SeedHeightInSeaScales.Y, wave.Y / waveScale);
        if (high <= 0.0f) return new Probe(0.0f, _wind);
        var point = source + _steepness * new Vector2(wave.X, wave.Z);
        float depth = _bed.SampleWaterColumn(point, OffshoreRiseMeters).X;
        if (depth + wave.Y < MinimumWaterColumnM) return new Probe(0.0f, _wind);
        Vector3 dx = (sea.SampleDisplacement(source + Vector2.Right * ProbeStepM, ProbeGridSpanM) - wave) / ProbeStepM;
        Vector3 dz = (sea.SampleDisplacement(source + Vector2.Down * ProbeStepM, ProbeGridSpanM) - wave) / ProbeStepM;
        Vector2 jx = Vector2.Right + _steepness * new Vector2(dx.X, dx.Z);
        Vector2 jz = Vector2.Down + _steepness * new Vector2(dz.X, dz.Z);
        float area = jx.Cross(jz);
        Vector2 slope = new Vector2(jz.Y * dx.Y - jx.Y * dz.Y, jx.X * dz.Y - jz.X * dx.Y) / Mathf.Max(0.22f, area);
        float threshold = Mathf.Lerp(SeedCompression.X, SeedCompression.Y, storm) - ShoalCompressionRelief * CoastalBathymetry.ShoalingWeight(depth);
        float pinch = Mathf.SmoothStep(threshold, threshold + 0.12f, 1.0f - area);
        float spills = 1.0f - Mathf.SmoothStep(0.04f, 0.38f, slope.Dot(_wind) / waveScale);
        Vector2 normal = (_wind - slope.LimitLength(0.62f)).Normalized();
        return new Probe(high * pinch * spills, normal);
    }

    private void Track(ref Event item, Vector2 eye, float clock, float dt, float scale, float storm, FftSea sea)
    {
        if (item.Life <= 0.0f) return;
        Vector2 predicted = item.Origin + item.Velocity * dt;
        if (clock >= item.Birth + item.Life || predicted.DistanceSquaredTo(eye) > SurveyRadiusM * SurveyRadiusM * 1.8f)
        {
            item.Life = 0.0f;
            return;
        }
        Probe center = ReadInstability(predicted, scale, storm, sea);
        float ahead = ReadInstability(predicted + item.Normal * ProbeStepM, scale, storm, sea).Score;
        float behind = ReadInstability(predicted - item.Normal * ProbeStepM, scale, storm, sea).Score;
        float correction = Mathf.Clamp(ahead - behind, -1.0f, 1.0f);
        item.Normal = item.Normal.Lerp(center.Normal, 0.16f).Normalized();
        float speed = Mathf.Lerp(FairStormCrestSpeedMps.X, FairStormCrestSpeedMps.Y, storm) + correction * 4.0f;
        item.Velocity = item.Velocity.Lerp(item.Normal * speed, 0.36f);
        item.Origin = predicted + item.Normal * (correction * dt * 3.0f);
        float target = Mathf.Max(center.Score, Mathf.Max(ahead, behind) * 0.74f);
        item.Energy = Mathf.MoveToward(item.Energy, target, dt * LostCrestDecayPerSecond);
    }

    private int FreeSlot()
    {
        for (int i = 0; i < Capacity; i++)
            if (_events[i].Life <= 0.0f) return i;
        return -1;
    }

    private bool Occupied(Vector2 candidate)
    {
        foreach (var item in _events)
        {
            if (item.Life <= 0.0f) continue;
            var offset = candidate - item.Origin;
            if (Mathf.Abs(offset.Dot(item.Normal)) < 3.4f && Mathf.Abs(offset.Cross(item.Normal)) < 7.2f)
                return true;
        }
        return false;
    }

    private static Event NewEvent(Vector2 p, Probe probe, float clock, float storm, int sequence)
    {
        float seed = (float)((sequence * 0.618033988749895) % 1.0);
        return new Event
        {
            Origin = p, Normal = probe.Normal, Velocity = probe.Normal * Mathf.Lerp(FairStormCrestSpeedMps.X, FairStormCrestSpeedMps.Y, storm),
            Birth = clock, Life = Mathf.Lerp(2.1f, 3.8f, seed), Energy = probe.Score, Seed = seed,
            Side = sequence % 2 == 0 ? 1.0f : -1.0f
        };
    }

    public bool TrySegment(int index, float clock, float storm, float activity, out CrestSegment segment)
    {
        var item = _events[index];
        segment = default;
        float age = clock - item.Birth;
        if (item.Life <= 0.0f || age <= 0.0f || age >= item.Life) return false;
        float rise = Mathf.SmoothStep(0.0f, 0.32f, age);
        float fall = Mathf.SmoothStep(0.0f, 0.64f, item.Life - age);
        float strength = item.Energy * rise * fall * activity;
        if (strength < 0.008f) return false;
        float spread = Mathf.Lerp(2.2f, 4.7f, storm) * age;
        float halfLength = 0.38f + spread * (0.65f + 0.24f * item.Seed);
        Vector2 tangent = new(-item.Normal.Y, item.Normal.X);
        Vector2 origin = item.Origin + item.Velocity * Mathf.Clamp(clock - _surveyClock, 0.0f, SurveyPeriodS);
        origin += tangent * item.Side * spread * 0.40f;
        float width = Mathf.Lerp(0.98f, 1.78f, storm) * (0.88f + 0.26f * item.Seed);
        float bend = (item.Seed - 0.5f) * Mathf.Min(2.8f, halfLength * 0.55f);
        segment = new CrestSegment(origin, item.Normal, halfLength, width, strength, bend, item.Seed, item.Side);
        return true;
    }
}
