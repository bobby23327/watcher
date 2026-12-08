using System;

namespace Watcher.Domain.Weather;

/// <summary>An advancing half-plane in chart metres. Positive depth is on its permanently covered side.</summary>
public sealed class SquallFront
{
    public const float AnimationPeriodSeconds = 4096f;
    public const double FullFormationSeconds = 90d;
    private const double FormationFractionOfApproach = 0.25d;
    private const int GustsPerPeriod = 128;
    private const double KilometresPerMetre = 0.001d;
    private const double BroadBendMetres = 320d, LocalBendMetres = 120d;
    private const double BroadFrequency = 0.69d, LocalFrequency = 2.05d;
    private const double MaximumBendMetres = BroadBendMetres + LocalBendMetres;
    private const double CoverStartsMetres = -80d, FullCoverMetres = 240d;
    private const double WindBeginsMetres = -490d;
    private const float InteriorWindTrough = 20f, InteriorWindRange = 16f;
    private const float RainBandTrough = 22f, RainBandRange = 48f;
    private double _slowBandPhase, _gustBandPhase;
    public float FromDegrees { get; }
    public float East { get; }
    public float South { get; }
    public float SpeedMetresPerSecond { get; }
    public int Seed { get; }
    public float Phase { get; }
    public double InitialPlaneMetres { get; private set; }
    public double AgeSeconds { get; private set; }
    public double FormationSeconds { get; }
    public float Strength { get; private set; }
    public double PlaneMetres => InitialPlaneMetres + AgeSeconds * SpeedMetresPerSecond;
    public float AnimationSeconds { get; private set; }

    public SquallFront(float fromDegrees, double initialPlaneMetres, float speedMetresPerSecond, int seed,
        double ageSeconds = 0, double formationSeconds = 0)
    {
        if (!float.IsFinite(fromDegrees) || fromDegrees is < 0 or >= 360)
            throw new ArgumentOutOfRangeException(nameof(fromDegrees));
        if (!double.IsFinite(initialPlaneMetres)) throw new ArgumentOutOfRangeException(nameof(initialPlaneMetres));
        if (!float.IsFinite(speedMetresPerSecond) || speedMetresPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(speedMetresPerSecond));
        if (!double.IsFinite(formationSeconds) || formationSeconds < 0) throw new ArgumentOutOfRangeException(nameof(formationSeconds));
        FormationSeconds = formationSeconds;
        (FromDegrees, InitialPlaneMetres, SpeedMetresPerSecond, Seed) = (fromDegrees, initialPlaneMetres, speedMetresPerSecond, seed);
        var (sine, cosine) = double.SinCosPi(fromDegrees / 180d);
        (East, South) = (-(float)sine, (float)cosine);
        Phase = (unchecked((uint)seed * 2654435761u) >> 8) * (1f / 16777216f);
        Advance(ageSeconds);
    }

    public static SquallFront Approaching(double eastMetres, double southMetres, float fromDegrees,
        float distanceMetres, float speedMetresPerSecond, int seed) =>
        Approaching(eastMetres, southMetres, fromDegrees, distanceMetres, speedMetresPerSecond, seed, mature: false);

    public static SquallFront Approaching(double eastMetres, double southMetres, float fromDegrees,
        float distanceMetres, float speedMetresPerSecond, int seed, bool mature)
    {
        if (!float.IsFinite(distanceMetres)) throw new ArgumentOutOfRangeException(nameof(distanceMetres));
        double duration = mature ? 0d : Math.Min(FullFormationSeconds,
            Math.Max(0d, distanceMetres) * FormationFractionOfApproach / speedMetresPerSecond);
        var front = new SquallFront(fromDegrees, 0, speedMetresPerSecond, seed, formationSeconds: duration);
        // Anchor the curved lip itself at the requested distance, including its bend at this longitude.
        front.InitialPlaneMetres = -front.DepthMetres(eastMetres, southMetres) - distanceMetres;
        return front;
    }

    public SquallFront WithAdjustedApproach(double anchorEastMetres, double anchorSouthMetres,
        float maxRemainingDistanceMetres, float newSpeedMetresPerSecond)
    {
        if (!float.IsFinite(maxRemainingDistanceMetres) || maxRemainingDistanceMetres < 0f)
            throw new ArgumentOutOfRangeException(nameof(maxRemainingDistanceMetres));
        if (!float.IsFinite(newSpeedMetresPerSecond) || newSpeedMetresPerSecond <= 0f)
            throw new ArgumentOutOfRangeException(nameof(newSpeedMetresPerSecond));
        double remaining = -DepthMetres(anchorEastMetres, anchorSouthMetres);
        double advance = Math.Max(0d, remaining - maxRemainingDistanceMetres);
        if (advance == 0d && SpeedMetresPerSecond == newSpeedMetresPerSecond) return this;

        // Rebase the plane for the new speed while retaining the time used by formation and gusts.
        double targetPlane = PlaneMetres + advance;
        double travel = AgeSeconds * newSpeedMetresPerSecond;
        double initialPlane = targetPlane - travel;
        if (initialPlane + travel < targetPlane) initialPlane = Math.BitIncrement(initialPlane);
        return new(FromDegrees, initialPlane, newSpeedMetresPerSecond, Seed, AgeSeconds, FormationSeconds);
    }

    public void Advance(double seconds)
    {
        double age = AgeSeconds + seconds;
        if (!double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(InitialPlaneMetres + age * SpeedMetresPerSecond))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        AgeSeconds = age;
        Strength = age >= FormationSeconds ? 1f : Smooth(0d, FormationSeconds, age);
        double cyclicSeconds = age % AnimationPeriodSeconds;
        AnimationSeconds = (float)cyclicSeconds;
        double drift = Math.Tau * cyclicSeconds / AnimationPeriodSeconds;
        _slowBandPhase = Phase * Math.Tau + 11 * drift;
        _gustBandPhase = Phase * Math.Tau - GustsPerPeriod * drift;
    }

    private double AlongKm(double eastMetres, double southMetres) =>
        (-South * eastMetres + East * southMetres) * KilometresPerMetre;

    // Also evaluated in cloud_wall_field.gdshaderinc by view rays and directional light receivers.
    private double BendMetres(double alongKm) =>
        BroadBendMetres * Math.Sin(alongKm * BroadFrequency + Phase * Math.Tau) +
        LocalBendMetres * Math.Sin(alongKm * LocalFrequency - Phase * (2 * Math.Tau));

    public double DepthMetres(double eastMetres, double southMetres)
    {
        ValidateChartPoint(eastMetres, southMetres);
        return PlaneDepth(eastMetres, southMetres) + BendMetres(AlongKm(eastMetres, southMetres));
    }

    private double PlaneDepth(double eastMetres, double southMetres) =>
        PlaneMetres - East * eastMetres - South * southMetres;

    public RainFrontSnapshot CaptureRain(double eastOriginMetres, double southOriginMetres)
    {
        ValidateChartPoint(eastOriginMetres, southOriginMetres);
        double along = AlongKm(eastOriginMetres, southOriginMetres);
        double normal = East * eastOriginMetres + South * southOriginMetres;
        return new(East, South, (float)(PlaneMetres - normal), Strength,
            WrapPhase(along * BroadFrequency + Phase * Math.Tau),
            WrapPhase(along * LocalFrequency - Phase * (2 * Math.Tau)),
            WrapPhase(along * 1.8 + _slowBandPhase),
            WrapPhase(normal * 0.01 + along * 1.45 + _gustBandPhase));
    }

    private static float WrapPhase(double radians) => (float)(radians % Math.Tau);

    public static float Cover(double depthMetres) => Smooth(CoverStartsMetres, FullCoverMetres, depthMetres);

    public float CoverAt(double eastMetres, double southMetres)
    {
        ValidateChartPoint(eastMetres, southMetres);
        double plane = PlaneDepth(eastMetres, southMetres);
        if (Strength == 0 || plane + MaximumBendMetres <= CoverStartsMetres) return 0f;
        if (plane - MaximumBendMetres >= FullCoverMetres) return Strength;
        return Strength * Cover(plane + BendMetres(AlongKm(eastMetres, southMetres)));
    }

    /// <summary>Conservatively includes every gust which could reach the given chart-space disk.</summary>
    public bool WindCanReach(double eastMetres, double southMetres, double radiusMetres)
    {
        ValidateChartPoint(eastMetres, southMetres);
        if (!double.IsFinite(radiusMetres) || radiusMetres < 0) throw new ArgumentOutOfRangeException(nameof(radiusMetres));
        if (Strength == 0f) return false;
        double reach = radiusMetres * (Math.Abs(East) + Math.Abs(South));
        double plane = PlaneDepth(eastMetres, southMetres);
        if (plane + reach + MaximumBendMetres <= WindBeginsMetres) return false;
        if (plane - MaximumBendMetres > WindBeginsMetres) return true;
        // The sine derivatives bound the additional depth reachable along the curved edge.
        const double bendSlope = KilometresPerMetre * (BroadBendMetres * BroadFrequency + LocalBendMetres * LocalFrequency);
        return plane + BendMetres(AlongKm(eastMetres, southMetres)) + reach * (1d + bendSlope) > WindBeginsMetres;
    }

    public AirReading SampleAir(AirReading air, double eastMetres, double southMetres)
    {
        var wind = SampleWind(air.Wind, eastMetres, southMetres, out double depth, out float band);
        float rain = depth <= RainFieldMath.WallRainStart() ? air.RainRate : Math.Max(air.RainRate,
            Strength * RainFieldMath.WallRainEnvelope((float)depth) * (RainBandTrough + RainBandRange * band));
        return new(wind, rain);
    }

    public WindReading SampleWind(WindReading wind, double eastMetres, double southMetres) =>
        SampleWind(wind, eastMetres, southMetres, out _, out _);

    private WindReading SampleWind(WindReading wind, double eastMetres, double southMetres, out double depth, out float band)
    {
        ValidateChartPoint(eastMetres, southMetres);
        double normalMetres = East * eastMetres + South * southMetres;
        depth = PlaneMetres - normalMetres;
        band = 0f;
        if (Strength == 0f || depth <= WindBeginsMetres - MaximumBendMetres) return wind;
        double along = AlongKm(eastMetres, southMetres);
        depth += BendMetres(along);
        float windWeight = Strength * Smooth(WindBeginsMetres, RainFieldMath.WallFullStrengthDepth(), depth);
        if (windWeight == 0f) return wind;
        double slow = Math.Sin(along * 1.8 + _slowBandPhase);
        // Gusts cross a fixed point about every 32 s; the sub-kilometre band travels with the outflow.
        double passing = Math.Sin(normalMetres * 0.01 + along * 1.45 + _gustBandPhase + 0.65 * slow);
        band = (float)(0.5 + 0.5 * (0.77 * passing + 0.23 * slow));
        float outflowSpeed = InteriorWindTrough + InteriorWindRange * band;
        var outflow = new WindReading(FromDegrees, Math.Max(wind.Speed, outflowSpeed));
        return wind.BlendTo(outflow, windWeight);
    }

    private static void ValidateChartPoint(double eastMetres, double southMetres)
    {
        if (!double.IsFinite(eastMetres)) throw new ArgumentOutOfRangeException(nameof(eastMetres));
        if (!double.IsFinite(southMetres)) throw new ArgumentOutOfRangeException(nameof(southMetres));
    }

    private static float Smooth(double minimum, double maximum, double value)
    {
        double t = Math.Clamp((value - minimum) / (maximum - minimum), 0, 1);
        return (float)(t * t * (3 - 2 * t));
    }
}
