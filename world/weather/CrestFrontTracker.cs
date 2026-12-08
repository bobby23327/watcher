using Godot;
using System;

internal readonly record struct CrestSegment(Vector2 Center, Vector2 Normal, float HalfLength, float Width,
    float Strength, float Bend, float Seed, float AdvanceSide, float Progress = 0.0f)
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
    private const float CorrectionHorizonS = SurveyPeriodS * 2.0f;
    private const float BreakingOnsetS = 0.32f;
    private const float InitialHalfLengthM = 0.38f;
    private const float LateralDriftFraction = 0.40f;
    private const int TrialSites = 88;
    private const int MaxBirthsPerSurvey = 4;
    private const float ProbeStepM = 1.20f;
    internal const float ProbeGridSpanM = 0.8f;
    private const float MinimumBirthScore = 0.36f;
    private const float ContinuingRidgeScore = MinimumBirthScore * 0.5f;
    private const float LostCrestDecayPerSecond = 2.2f;
    private const float MinimumWaterColumnM = 0.35f;
    private const float VisibleStrength = 0.008f;
    private const float ShoalCompressionRelief = 0.026f;
    private static readonly Vector2 BreakerHeightDepthRatio = new(0.56f, 0.94f);
    private static readonly Vector2 SwashFaceSlope = new(0.09f, 0.34f);
    private static readonly Vector2 WindFaceSlope = new(0.35f, 0.73f);
    private static readonly Vector2 FairStormCrestSpeedMps = new(3.1f, 5.9f);
    private static readonly Vector2 SeedHeightInSeaScales = new(0.27f, 0.82f);
    private static readonly Vector2 SeedCompression = new(0.057f, 0.115f);
    private readonly Event[] _events = new Event[Capacity];
    private Vector2 _wind;
    private readonly float _steepness;
    private readonly CoastalBathymetry _bed;
    private readonly CrestSurveySites _sites;
    private readonly Func<Vector2, float, Vector3> _publishedSurface;
    private readonly Func<Vector2, bool> _usesPublishedSurface;
    private Func<Vector2, float> _voyageDepthAt;
    private Func<Vector2, float> _voyageRiseHeightAt;
    public float OffshoreRiseMeters { get; set; }
    public float TideLevel { get; set; }
    public float MeanHeightAt(Vector2 point) =>
        _voyageRiseHeightAt != null ? _voyageRiseHeightAt(point) : _bed.OffshoreRiseAt(point, OffshoreRiseMeters);
    private float _surveyClock = float.NegativeInfinity;
    private int _sequence;
    internal Vector3I LastSurveyWork { get; private set; }

    private struct Event
    {
        public Vector2 Origin, Normal, Velocity;
        public CrestPose PreviousPose;
        public float Birth, Life, Energy, Seed, Side;
        public bool ObservedCore;
    }

    private readonly record struct CrestPose(Vector2 Origin, Vector2 Normal, float Energy);
    private readonly record struct Probe(float Score, Vector2 Normal);
    private enum Observation { Regular, MissedSurveys }

    public CrestFrontTracker(Vector2 wind, float steepness, CoastalBathymetry bed,
        Func<Vector2, float, Vector3> publishedSurface, Func<Vector2, bool> usesPublishedSurface)
    {
        if (!float.IsFinite(steepness) || steepness is < 0.0f or > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(steepness));
        SetWindHeading(wind);
        _steepness = steepness;
        _bed = bed ?? throw new ArgumentNullException(nameof(bed));
        _sites = new(_bed);
        _publishedSurface = publishedSurface;
        _usesPublishedSurface = usesPublishedSurface;
    }

    internal void EnableVoyageSoundings(Func<Vector2, float> depthAt, Func<Vector2, float> riseHeightAt = null)
    {
        _voyageDepthAt = depthAt ?? throw new ArgumentNullException(nameof(depthAt));
        _voyageRiseHeightAt = riseHeightAt;
        _sites.EnableVoyageSoundings(depthAt, riseHeightAt);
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
        LastSurveyWork = Vector3I.Zero;
    }

    public void Survey(Vector2 eye, float clock, float waveScale, float storm, FftSea sea)
    {
        LastSurveyWork = Vector3I.Zero;
        if (clock - _surveyClock < SurveyPeriodS)
            return;
        float elapsed = float.IsFinite(_surveyClock) ? clock - _surveyClock : 0.0f;
        var observation = elapsed > CorrectionHorizonS ? Observation.MissedSurveys : Observation.Regular;
        _surveyClock = clock;
        for (int i = 0; i < Capacity; i++)
            Track(ref _events[i], eye, clock, elapsed, waveScale, storm, sea, observation);
        DiscoverCrests(eye, clock, elapsed, waveScale, storm, sea, observation);
    }

    private void DiscoverCrests(Vector2 eye, float clock, float elapsed, float waveScale, float storm, FftSea sea, Observation observation)
    {
        int births = 0, budget = TrialSites;
        bool missedSurvey = observation == Observation.MissedSurveys;
        if (missedSurvey)
        {
            _sites.Locate(eye, TideLevel, OffshoreRiseMeters, sea.RmsMeters.Length(), _steepness, _publishedSurface ?? sea.SampleDisplacement);
            budget -= CrestSurveySites.FieldSamples;
        }
        Event narrowOnset = default;
        int rank = 0;
        while (budget > 0 && births < MaxBirthsPerSurvey)
        {
            int slot = FreeSlot();
            if (slot < 0) break;
            _sequence++;
            Vector2 p = missedSurvey ? _sites.Ranked(rank++) : CrestSurveySites.Regular(eye, _sequence);
            budget--;
            Probe probe = ReadInstability(p, waveScale, storm, sea, observation);
            if (probe.Score < (missedSurvey ? ContinuingRidgeScore : MinimumBirthScore) || Occupied(p))
                continue;
            var item = NewEvent(p, probe, clock, storm, _sequence);
            if (missedSurvey && !ConfirmObservedRidge(ref item, ref narrowOnset, ref budget, clock, elapsed, waveScale, storm, sea))
                continue;
            _events[slot] = item;
            births++;
        }
        int narrow = births < MaxBirthsPerSurvey ? SeedNarrowOnset(narrowOnset) : 0;
        LastSurveyWork = new(TrialSites - budget, births + narrow, missedSurvey ? births : 0);
    }

    private int SeedNarrowOnset(Event onset)
    {
        if (onset.Life <= 0 || Occupied(onset.Origin)) return 0;
        int slot = FreeSlot();
        if (slot < 0) return 0;
        // A missed survey measured this isolated core already breaking. Its span still starts at zero elapsed age.
        onset.ObservedCore = true;
        _events[slot] = onset;
        return 1;
    }

    private bool ConfirmObservedRidge(ref Event item, ref Event narrowOnset, ref int budget, float clock,
        float elapsed, float scale, float storm, FftSea sea)
    {
        if (budget >= 2)
        {
            budget -= 2;
            if (ObserveRidgeExtent(ref item, clock, elapsed, scale, storm, sea)) return true;
        }
        if (item.Energy >= MinimumBirthScore && item.Energy > narrowOnset.Energy) narrowOnset = item;
        return false;
    }

    private bool ObserveRidgeExtent(ref Event item, float clock, float elapsed, float scale, float storm, FftSea sea)
    {
        var tangent = new Vector2(-item.Normal.Y, item.Normal.X);
        float left = ReadInstability(item.Origin - tangent * ProbeStepM, scale, storm, sea, Observation.MissedSurveys).Score;
        float right = ReadInstability(item.Origin + tangent * ProbeStepM, scale, storm, sea, Observation.MissedSurveys).Score;
        bool both = Mathf.Min(left, right) >= ContinuingRidgeScore;
        if (!both && Mathf.Max(left, right) < ContinuingRidgeScore) return false;
        if (Mathf.Max(item.Energy, Mathf.Max(left, right)) < MinimumBirthScore) return false;
        // A ridge already breaking across neighbouring parcels has grown during the missed observation interval.
        float halfLength = both ? ProbeStepM : ProbeStepM * 0.5f;
        if (!both) item.Origin += tangent * (right > left ? halfLength : -halfLength);
        float age = (halfLength - InitialHalfLengthM) / GrowthSpeed(storm, item.Seed);
        age = Mathf.Min(age, Mathf.Min(elapsed, BreakingOnsetS));
        item.Birth = clock - age;
        item.Origin -= tangent * (item.Side * SpreadSpeed(storm) * age * LateralDriftFraction);
        item.PreviousPose = new(item.Origin, item.Normal, item.Energy);
        return true;
    }

    private static float SpreadSpeed(float storm) => Mathf.Lerp(2.2f, 4.7f, storm);
    private static float GrowthSpeed(float storm, float seed) => SpreadSpeed(storm) * (0.65f + 0.24f * seed);

    private Vector3 SampleParcel(Vector2 source, FftSea sea, bool published) =>
        published ? _publishedSurface(source, ProbeGridSpanM) : sea.SampleDisplacement(source, ProbeGridSpanM);

    private Probe ReadInstability(Vector2 source, float waveScale, float storm, FftSea sea, Observation observation)
    {
        bool published = _publishedSurface != null && (observation == Observation.MissedSurveys || _usesPublishedSurface(source));
        Vector3 wave = SampleParcel(source, sea, published);
        float high = Mathf.SmoothStep(SeedHeightInSeaScales.X, SeedHeightInSeaScales.Y, wave.Y / waveScale);
        if (wave.Y <= 0 || (high <= 0 && observation == Observation.Regular)) return new Probe(0.0f, _wind);
        var point = source + _steepness * new Vector2(wave.X, wave.Z);
        float depth = _voyageDepthAt is null
            ? _bed.SampleWaterColumn(point, OffshoreRiseMeters).X
            : _voyageDepthAt(point) + MeanHeightAt(point);
        if (_voyageDepthAt != null || observation == Observation.MissedSurveys) depth += TideLevel;
        if (depth + wave.Y < MinimumWaterColumnM) return new Probe(0.0f, _wind);
        Vector3 dx = (SampleParcel(source + Vector2.Right * ProbeStepM, sea, published) - wave) / ProbeStepM;
        Vector3 dz = (SampleParcel(source + Vector2.Down * ProbeStepM, sea, published) - wave) / ProbeStepM;
        Vector2 jx = Vector2.Right + _steepness * new Vector2(dx.X, dx.Z);
        Vector2 jz = Vector2.Down + _steepness * new Vector2(dz.X, dz.Z);
        float area = jx.Cross(jz);
        Vector2 slope = new Vector2(jz.Y * dx.Y - jx.Y * dz.Y, jx.X * dz.Y - jz.X * dx.Y) / Mathf.Max(0.22f, area);
        float threshold = Mathf.Lerp(SeedCompression.X, SeedCompression.Y, storm) - ShoalCompressionRelief * CoastalBathymetry.ShoalingWeight(depth);
        float pinch = Mathf.SmoothStep(threshold, threshold + 0.12f, 1.0f - area);
        float spills = 1.0f - Mathf.SmoothStep(0.04f, 0.38f, slope.Dot(_wind) / waveScale);
        Vector2 normal = (_wind - slope.LimitLength(0.62f)).Normalized();
        float score = high * pinch * spills;
        if (observation == Observation.MissedSurveys)
            score = Mathf.Max(score, SurfaceSpill(wave.Y, depth, slope, high, 1.0f - area, threshold, storm));
        return new Probe(score, normal);
    }

    private float SurfaceSpill(float height, float depth, Vector2 slope, float high, float compression, float threshold, float storm)
    {
        // A sparse observer can encounter an already spilling shoal or wind face between spectral onsets.
        // These are the depth-limited and wind-face terms used by the visible lip in ocean_surface.gdshaderinc.
        float wet = Mathf.SmoothStep(0.04f, 0.45f, depth + height);
        float ratio = 2.0f * height / Mathf.Max(depth, 0.28f);
        float breaker = Mathf.SmoothStep(BreakerHeightDepthRatio.X, BreakerHeightDepthRatio.Y, ratio);
        float shore = wet * breaker * Mathf.SmoothStep(SwashFaceSlope.X, SwashFaceSlope.Y, slope.Length());
        float wind = Mathf.SmoothStep(WindFaceSlope.X, WindFaceSlope.Y, -slope.Dot(_wind));
        return Mathf.Max(CoastalBathymetry.ShoalingWeight(depth) * shore, high * wind * storm * Mathf.SmoothStep(0.025f, threshold, compression));
    }

    private void Track(ref Event item, Vector2 eye, float clock, float elapsed, float scale, float storm, FftSea sea, Observation observation)
    {
        if (item.Life <= 0.0f) return;
        if (clock >= item.Birth + item.Life)
        {
            item.Life = 0.0f;
            return;
        }
        Vector2 predicted = item.Origin + item.Velocity * elapsed;
        if (predicted.DistanceSquaredTo(eye) > SurveyRadiusM * SurveyRadiusM * 1.8f)
        {
            item.Life = 0.0f;
            return;
        }
        Probe center = ReadInstability(predicted, scale, storm, sea, observation);
        float ahead = ReadInstability(predicted + item.Normal * ProbeStepM, scale, storm, sea, observation).Score;
        float behind = ReadInstability(predicted - item.Normal * ProbeStepM, scale, storm, sea, observation).Score;
        float correction = Mathf.Clamp(ahead - behind, -1.0f, 1.0f);
        var previousPose = PresentedPose(item, elapsed);
        item.Normal = item.Normal.Lerp(center.Normal, 0.16f).Normalized();
        float speed = Mathf.Lerp(FairStormCrestSpeedMps.X, FairStormCrestSpeedMps.Y, storm) + correction * 4.0f;
        item.Velocity = item.Velocity.Lerp(item.Normal * speed, 0.36f);
        item.Origin = predicted + item.Normal * (correction * Mathf.Min(elapsed, CorrectionHorizonS) * 3.0f);
        float target = Mathf.Max(center.Score, Mathf.Max(ahead, behind) * 0.74f);
        item.Energy = Mathf.MoveToward(item.Energy, target, elapsed * LostCrestDecayPerSecond);
        item.PreviousPose = observation == Observation.Regular ? previousPose : new(item.Origin, item.Normal, item.Energy);
        if (observation == Observation.MissedSurveys && item.Energy < VisibleStrength) item.Life = 0.0f;
    }

    private static CrestPose PresentedPose(in Event item, float elapsed)
    {
        float step = Mathf.Clamp(elapsed, 0.0f, SurveyPeriodS);
        // Spread survey corrections across the next interval so the lip and its foam source stay aligned without jumping.
        float blend = Mathf.SmoothStep(0.0f, SurveyPeriodS, step);
        var previous = item.PreviousPose;
        return new(previous.Origin.Lerp(item.Origin, blend) + item.Velocity * step,
            previous.Normal.Lerp(item.Normal, blend).Normalized(), Mathf.Lerp(previous.Energy, item.Energy, blend));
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
            PreviousPose = new(p, probe.Normal, probe.Score),
            Birth = clock, Life = Mathf.Lerp(2.1f, 3.8f, seed), Energy = probe.Score, Seed = seed,
            Side = sequence % 2 == 0 ? 1.0f : -1.0f
        };
    }

    public bool TrySegment(int index, float clock, float storm, float activity, out CrestSegment segment)
    {
        var item = _events[index];
        segment = default;
        float age = clock - item.Birth;
        if (item.Life <= 0.0f || age < 0.0f || age >= item.Life) return false;
        var pose = PresentedPose(item, clock - _surveyClock);
        float rise = item.ObservedCore ? 1.0f : Mathf.SmoothStep(0.0f, BreakingOnsetS, age);
        float fall = Mathf.SmoothStep(0.0f, 0.64f, item.Life - age);
        float strength = pose.Energy * rise * fall * activity;
        if (strength < VisibleStrength) return false;
        float spread = SpreadSpeed(storm) * age;
        float halfLength = InitialHalfLengthM + spread * (0.65f + 0.24f * item.Seed);
        Vector2 tangent = new(-pose.Normal.Y, pose.Normal.X);
        Vector2 origin = pose.Origin + tangent * (item.Side * spread * LateralDriftFraction);
        float width = Mathf.Lerp(0.98f, 1.78f, storm) * (0.88f + 0.26f * item.Seed);
        float bend = (item.Seed - 0.5f) * Mathf.Min(2.8f, halfLength * 0.55f);
        segment = new CrestSegment(origin, pose.Normal, halfLength, width, strength, bend, item.Seed, item.Side, age / item.Life);
        return true;
    }
}
