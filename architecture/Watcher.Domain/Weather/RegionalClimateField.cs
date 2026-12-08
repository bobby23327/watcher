using System;

namespace Watcher.Domain.Weather;

public sealed class RegionalClimateField
{
    public const float SpatialWindSpeedThresholdMps = 0.45f;
    public const float SpatialWindBearingThresholdDegrees = 3.0f;

    private const double HoursPerDay = 24.0d;
    private const double PeakDiurnalHour = 15.0d;
    private const double PrimaryPressurePeriodHours = 17.3d;
    private const double SecondaryPressurePeriodHours = 10.9d;
    private const double TertiaryPressurePeriodHours = 6.7d;
    private const double PrimaryBearingPeriodHours = 19.7d;
    private const double SecondaryBearingPeriodHours = 8.9d;
    private const double SpatialAdvectionMetresPerGameHour = 720.0d;
    private const double SpatialCrossMeanderMetres = 320.0d;
    private const float CloudWallMaxInflowConvergence = 0.82f;
    private const float CloudWallCoverExclusionThreshold = 0.10f;
    private const int MaxCandidatePlacementAttempts = 6;

    public RegionalClimateProfile Profile { get; }

    public RegionalClimateField(RegionalClimateProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();
        Profile = profile;
    }

    public static double HoursPerEnvironmentSecond(double daySeconds)
    {
        if (!double.IsFinite(daySeconds) || daySeconds <= 0d)
            throw new ArgumentOutOfRangeException(nameof(daySeconds));
        return HoursPerDay / daySeconds;
    }

    public static double ToClimateHours(double playbackSeconds, double daySeconds)
    {
        if (!double.IsFinite(playbackSeconds) || playbackSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
        return playbackSeconds * HoursPerEnvironmentSecond(daySeconds);
    }

    public SynopticState EvaluateSynoptic(int seed, double playbackSeconds, double daySeconds, double solarHour)
    {
        ValidateSolarHour(solarHour);
        double hours = ToClimateHours(playbackSeconds, daySeconds);
        (double pressureNorm, double pressureDerivPerHour) = EvaluatePressureWave(seed, hours);
        float pressureSpan = Profile.MaxPressureHpa - Profile.MinPressureHpa;
        float pressure = Profile.MinPressureHpa + (float)(pressureNorm * pressureSpan);
        float trend = (float)(pressureDerivPerHour * pressureSpan);
        float diurnal = EvaluateDiurnalFactor(solarHour);
        float instability = ComputeInstability(pressureNorm, trend, diurnal);
        WindReading prevailing = EvaluatePrevailingWind(seed, hours, pressureNorm, trend, diurnal);
        return new(hours, pressure, trend, instability, prevailing, diurnal);
    }

    public WindReading SampleWindAt(int seed, double chartEastMetres, double chartSouthMetres,
        double playbackSeconds, double daySeconds, double solarHour, SquallFront? cloudWall = null)
    {
        ValidateChartPoint(chartEastMetres, chartSouthMetres);
        var synoptic = EvaluateSynoptic(seed, playbackSeconds, daySeconds, solarHour);
        return SampleWindFromSynoptic(seed, synoptic, chartEastMetres, chartSouthMetres, playbackSeconds, cloudWall);
    }

    public float LocalConvectiveIndexAt(int seed, double chartEastMetres, double chartSouthMetres,
        double playbackSeconds, double daySeconds, double solarHour)
    {
        ValidateChartPoint(chartEastMetres, chartSouthMetres);
        var synoptic = EvaluateSynoptic(seed, playbackSeconds, daySeconds, solarHour);
        (float _, float moistureWave) = EvaluateSpatialWaves(seed, synoptic, chartEastMetres, chartSouthMetres);
        return Math.Clamp(synoptic.Instability + 0.22f * moistureWave, 0f, 1f);
    }

    public bool WindVariesWithin(int seed, double centerEastMetres, double centerSouthMetres, float radiusMetres,
        double playbackSeconds, double daySeconds, double solarHour, float activeWindWeight, SquallFront? cloudWall = null)
    {
        ValidateChartPoint(centerEastMetres, centerSouthMetres);
        if (!float.IsFinite(radiusMetres) || radiusMetres < 0f)
            throw new ArgumentOutOfRangeException(nameof(radiusMetres));
        if (!float.IsFinite(activeWindWeight) || activeWindWeight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(activeWindWeight));
        if (radiusMetres == 0f || activeWindWeight <= 0.001f) return false;

        var synoptic = EvaluateSynoptic(seed, playbackSeconds, daySeconds, solarHour);
        var center = SampleWindFromSynoptic(seed, synoptic, centerEastMetres, centerSouthMetres, playbackSeconds, cloudWall);
        return ExceedsProbeDelta(seed, synoptic, center, centerEastMetres + radiusMetres, centerSouthMetres, playbackSeconds, activeWindWeight, cloudWall)
            || ExceedsProbeDelta(seed, synoptic, center, centerEastMetres - radiusMetres, centerSouthMetres, playbackSeconds, activeWindWeight, cloudWall)
            || ExceedsProbeDelta(seed, synoptic, center, centerEastMetres, centerSouthMetres + radiusMetres, playbackSeconds, activeWindWeight, cloudWall)
            || ExceedsProbeDelta(seed, synoptic, center, centerEastMetres, centerSouthMetres - radiusMetres, playbackSeconds, activeWindWeight, cloudWall);
    }

    public ClimateShowerCandidate? EvaluateShowerWindow(int seed, int windowIndex, double daySeconds,
        double anchorEastMetres, double anchorSouthMetres, double solarHourAtBirth, float showerWeight,
        SquallFront? cloudWall = null, bool protectNorthAurora = false)
    {
        ValidateChartPoint(anchorEastMetres, anchorSouthMetres);
        ValidateSolarHour(solarHourAtBirth);
        if (windowIndex < 0) throw new ArgumentOutOfRangeException(nameof(windowIndex));
        if (!float.IsFinite(showerWeight) || showerWeight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(showerWeight));
        if (showerWeight <= 0.01f || Profile.MaxClimateShowers == 0) return null;

        double secondsPerHour = daySeconds / HoursPerDay;
        double birthSeconds = windowIndex * Profile.ShowerWindowGameHours * secondsPerHour;
        var synoptic = EvaluateSynoptic(seed, birthSeconds, daySeconds, solarHourAtBirth);
        uint h0 = Hash((uint)seed, (uint)windowIndex, 0x9E3779B9u);
        float spawnChance = Math.Clamp((0.18f + 0.62f * synoptic.Instability) * showerWeight, 0f, 0.90f);
        if (UnitFloat(h0) > spawnChance) return null;

        double lifetimeHours = Profile.ShowerMinLifetimeGameHours +
            (Profile.ShowerMaxLifetimeGameHours - Profile.ShowerMinLifetimeGameHours) * UnitFloat(Hash(h0, 1u, 0x85EBCA6Bu));
        float peakRain = Profile.ShowerMinRainMmPerHour +
            (Profile.ShowerMaxRainMmPerHour - Profile.ShowerMinRainMmPerHour) *
            Math.Clamp(0.35f + 0.65f * synoptic.Instability * (0.65f + 0.35f * UnitFloat(Hash(h0, 2u, 0xC2B2AE35u))), 0f, 1f);

        if (!TrySelectShowerOrigin(h0, synoptic.PrevailingWind, anchorEastMetres, anchorSouthMetres, cloudWall,
                protectNorthAurora, out double east, out double south))
            return null;

        int cellSeed = unchecked((int)(Hash(h0, 99u, 0x27D4EB2Fu) & 0x7FFFFFFFu));
        return new(windowIndex, cellSeed, birthSeconds, lifetimeHours * secondsPerHour, east, south, peakRain);
    }

    public int WindowIndexAt(double playbackSeconds, double daySeconds) =>
        (int)Math.Floor(ToClimateHours(playbackSeconds, daySeconds) / Profile.ShowerWindowGameHours);

    private WindReading SampleWindFromSynoptic(int seed, SynopticState synoptic, double chartEastMetres,
        double chartSouthMetres, double playbackSeconds, SquallFront? cloudWall)
    {
        (float bearingWave, float speedWave) = EvaluateSpatialWaves(seed, synoptic, chartEastMetres, chartSouthMetres);
        float baseBearing = synoptic.PrevailingWind.FromDegrees;
        float spreadScale = 1f;
        if (cloudWall is { Strength: > 0f })
        {
            double ahead = -cloudWall.DepthMetres(chartEastMetres, chartSouthMetres);
            if (ahead < Profile.CloudWallInflowRangeMetres)
            {
                float pull = (1f - Smooth(0d, Profile.CloudWallInflowRangeMetres, Math.Max(0d, ahead))) *
                    cloudWall.Strength * CloudWallMaxInflowConvergence;
                baseBearing = BlendBearing(baseBearing, cloudWall.FromDegrees, pull);
                spreadScale = 1f + (Profile.CloudWallBearingSpreadScale - 1f) * pull;
            }
        }
        float bearing = WrapDegrees(baseBearing + bearingWave * Profile.SpatialBearingAmplitudeDegrees * spreadScale);
        float speed = Math.Clamp(synoptic.PrevailingWind.Speed + speedWave * Profile.SpatialSpeedAmplitudeMps,
            Profile.DailyWindSpeedFloorMps, Profile.DailyWindSpeedCapMps);
        return new(bearing, speed);
    }

    private bool ExceedsProbeDelta(int seed, SynopticState synoptic, WindReading center, double east, double south,
        double playbackSeconds, float activeWindWeight, SquallFront? cloudWall)
    {
        var probe = SampleWindFromSynoptic(seed, synoptic, east, south, playbackSeconds, cloudWall);
        float speedDiff = MathF.Abs(probe.Speed - center.Speed) * activeWindWeight;
        float bearingDiff = MathF.Abs(ShortestArcDegrees(center.FromDegrees, probe.FromDegrees)) * activeWindWeight;
        return speedDiff >= SpatialWindSpeedThresholdMps || bearingDiff >= SpatialWindBearingThresholdDegrees;
    }

    private bool TrySelectShowerOrigin(uint baseHash, WindReading prevailing, double anchorEast, double anchorSouth,
        SquallFront? cloudWall, bool protectNorthAurora, out double east, out double south)
    {
        double upwindRad = prevailing.FromDegrees * (Math.PI / 180.0d);
        double upwindEast = Math.Sin(upwindRad);
        double upwindSouth = -Math.Cos(upwindRad);
        double crossEast = -upwindSouth;
        double crossSouth = upwindEast;

        for (int attempt = 0; attempt < MaxCandidatePlacementAttempts; attempt++)
        {
            uint h = Hash(baseHash, (uint)(attempt + 10), 0x165667B1u);
            double range = Profile.ShowerMinRangeMetres + (Profile.ShowerMaxRangeMetres - Profile.ShowerMinRangeMetres) * UnitFloat(h);
            double lateralAngle = (UnitFloat(Hash(h, 3u, 0x9E3779B1u)) * 2.0d - 1.0d) * 1.15d;
            double along = Math.Cos(lateralAngle) * range;
            double cross = Math.Sin(lateralAngle) * range;
            double candidateEast = anchorEast + upwindEast * along + crossEast * cross;
            double candidateSouth = anchorSouth + upwindSouth * along + crossSouth * cross;

            if (cloudWall is { Strength: > 0f } && cloudWall.CoverAt(candidateEast, candidateSouth) > CloudWallCoverExclusionThreshold)
                continue;
            if (protectNorthAurora && IsInsideNorthAuroraSector(candidateEast - anchorEast, candidateSouth - anchorSouth))
                continue;
            east = candidateEast;
            south = candidateSouth;
            return true;
        }
        east = south = 0d;
        return false;
    }

    private bool IsInsideNorthAuroraSector(double deltaEast, double deltaSouth)
    {
        // Godot world north is -Z (negative south).
        double angleFromNorthDeg = Math.Abs(Math.Atan2(deltaEast, -deltaSouth) * (180.0d / Math.PI));
        return angleFromNorthDeg <= Profile.AuroraExclusionHalfAngleDegrees;
    }

    private (double Norm, double DerivPerHour) EvaluatePressureWave(int seed, double hours)
    {
        double p1 = PhaseOffset(seed, 1u);
        double p2 = PhaseOffset(seed, 2u);
        double p3 = PhaseOffset(seed, 3u);
        double w1 = Math.Tau / PrimaryPressurePeriodHours;
        double w2 = Math.Tau / SecondaryPressurePeriodHours;
        double w3 = Math.Tau / TertiaryPressurePeriodHours;

        double raw = 0.54d * Math.Sin(hours * w1 + p1) + 0.30d * Math.Sin(hours * w2 + p2) + 0.16d * Math.Sin(hours * w3 + p3);
        double deriv = 0.54d * w1 * Math.Cos(hours * w1 + p1) + 0.30d * w2 * Math.Cos(hours * w2 + p2) + 0.16d * w3 * Math.Cos(hours * w3 + p3);
        return (Math.Clamp(0.5d + 0.5d * raw, 0d, 1d), 0.5d * deriv);
    }

    private WindReading EvaluatePrevailingWind(int seed, double hours, double pressureNorm, float pressureTrend, float diurnal)
    {
        double b1 = PhaseOffset(seed, 11u);
        double b2 = PhaseOffset(seed, 12u);
        double w1 = Math.Tau / PrimaryBearingPeriodHours;
        double w2 = Math.Tau / SecondaryBearingPeriodHours;

        // Combine smooth sector meander with a trough-linked frontal veer.
        double meander = 0.65d * Math.Sin(hours * w1 + b1) + 0.35d * Math.Sin(hours * w2 + b2);
        double frontVeer = Math.Clamp(-pressureTrend / 6.0d, -1d, 1d) * Profile.FrontVeerMaxDegrees;
        float bearing = WrapDegrees(Profile.PrevailingCenterDegrees +
            (float)(meander * Profile.PrevailingSectorHalfSpanDegrees + frontVeer));

        float gradientDrive = Math.Clamp((float)(1.0d - pressureNorm) * 0.72f + MathF.Min(1f, MathF.Abs(pressureTrend) / 6f) * 0.35f, 0f, 1f);
        float baseSpeed = Profile.BaseWindSpeedMinMps + (Profile.BaseWindSpeedMaxMps - Profile.BaseWindSpeedMinMps) * gradientDrive;
        float diurnalSpeed = diurnal * 1.15f;
        float speed = Math.Clamp(baseSpeed + diurnalSpeed, Profile.DailyWindSpeedFloorMps, Profile.DailyWindSpeedCapMps);
        return new(bearing, speed);
    }

    private (float BearingWave, float SpeedWave) EvaluateSpatialWaves(int seed, SynopticState synoptic,
        double chartEastMetres, double chartSouthMetres)
    {
        // Advect along the fixed climatological axis by game hours so phase never accelerates at large playback times.
        double axisRad = Profile.PrevailingCenterDegrees * (Math.PI / 180.0d);
        double dirEast = -Math.Sin(axisRad);
        double dirSouth = Math.Cos(axisRad);
        double travel = synoptic.ClimateHours * SpatialAdvectionMetresPerGameHour;
        double cross = SpatialCrossMeanderMetres * Math.Sin(synoptic.ClimateHours * 0.41d + PhaseOffset(seed, 19u));
        double advectedEast = chartEastMetres - (dirEast * travel - dirSouth * cross);
        double advectedSouth = chartSouthMetres - (dirSouth * travel + dirEast * cross);

        double k1 = Math.Tau / Profile.SpatialWavelengthMetres;
        double k2 = Math.Tau / (Profile.SpatialWavelengthMetres * 0.58d);
        double phB1 = PhaseOffset(seed, 21u);
        double phB2 = PhaseOffset(seed, 22u);
        double phS1 = PhaseOffset(seed, 31u);
        double phS2 = PhaseOffset(seed, 32u);

        double b1 = Math.Sin((advectedEast * 0.866d + advectedSouth * 0.5d) * k1 + phB1)
            * Math.Cos((advectedEast * -0.5d + advectedSouth * 0.866d) * k1 * 0.77d + phB2);
        double b2 = Math.Sin((advectedEast * 0.38d - advectedSouth * 0.925d) * k2 + phB2 * 1.3d);
        double s1 = Math.Sin((advectedEast * 0.62d - advectedSouth * 0.785d) * k1 + phS1)
            * Math.Cos((advectedEast * 0.785d + advectedSouth * 0.62d) * k1 * 0.83d + phS2);
        double s2 = Math.Sin((advectedEast * -0.89d - advectedSouth * 0.456d) * k2 + phS2 * 1.7d);

        float bearingWave = Math.Clamp((float)(0.70d * b1 + 0.30d * b2), -1f, 1f);
        float speedWave = Math.Clamp((float)(0.70d * s1 + 0.30d * s2), -1f, 1f);
        return (bearingWave, speedWave);
    }

    private static float EvaluateDiurnalFactor(double solarHour) =>
        (float)Math.Cos((solarHour - PeakDiurnalHour) * (Math.Tau / HoursPerDay));

    private static float ComputeInstability(double pressureNorm, float pressureTrend, float diurnal)
    {
        float lowPressure = (float)(1.0d - pressureNorm);
        float fallingBonus = Math.Clamp(-pressureTrend * 0.045f, 0f, 0.22f);
        float diurnalBonus = diurnal * 0.14f;
        return Math.Clamp(0.15f + 0.72f * lowPressure + fallingBonus + diurnalBonus, 0f, 1f);
    }

    private static float WrapDegrees(float degrees)
    {
        float wrapped = degrees % 360f;
        return wrapped < 0f ? wrapped + 360f : wrapped;
    }

    private static float ShortestArcDegrees(float from, float to) => (to - from + 540f) % 360f - 180f;

    private static float BlendBearing(float from, float to, float weight) =>
        WrapDegrees(from + ShortestArcDegrees(from, to) * Math.Clamp(weight, 0f, 1f));

    private static float Smooth(double low, double high, double value)
    {
        double t = Math.Clamp((value - low) / (high - low), 0d, 1d);
        return (float)(t * t * (3d - 2d * t));
    }

    private static double PhaseOffset(int seed, uint salt) => UnitFloat(Hash((uint)seed, salt, 0x7FEB352Du)) * Math.Tau;

    private static uint Hash(uint a, uint b, uint c)
    {
        uint x = a * 747796405u + b * 2891336453u + c;
        x = ((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u;
        return (x >> 22) ^ x;
    }

    private static float UnitFloat(uint hash) => (hash >> 8) * (1f / 16777216f);

    private static void ValidateSolarHour(double solarHour)
    {
        if (!double.IsFinite(solarHour) || solarHour is < 0d or >= HoursPerDay)
            throw new ArgumentOutOfRangeException(nameof(solarHour));
    }

    private static void ValidateChartPoint(double east, double south)
    {
        if (!double.IsFinite(east)) throw new ArgumentOutOfRangeException(nameof(east));
        if (!double.IsFinite(south)) throw new ArgumentOutOfRangeException(nameof(south));
    }
}
