using System;

namespace Watcher.Domain.Weather;

/// <summary>An advancing half-plane in chart metres. Positive depth is on its permanently covered side.</summary>
public sealed class SquallFront
{
    public const float AnimationPeriodSeconds = 4096f;
    private const double KilometresPerMetre = 0.001d;
    private const double BroadBendMetres = 320d, LocalBendMetres = 120d;
    private const double GustBeginsMetres = -490d, GustArrivesMetres = -60d;
    private const double RainBeginsMetres = 110d, RainCoreMetres = 760d;
    public float FromDegrees { get; }
    public float East { get; }
    public float South { get; }
    public float SpeedMetresPerSecond { get; }
    public int Seed { get; }
    public float Phase { get; }
    public double InitialPlaneMetres { get; private set; }
    public double AgeSeconds { get; private set; }
    public double PlaneMetres => InitialPlaneMetres + AgeSeconds * SpeedMetresPerSecond;
    public float AnimationSeconds => (float)(AgeSeconds % AnimationPeriodSeconds);

    public SquallFront(float fromDegrees, double initialPlaneMetres, float speedMetresPerSecond, int seed, double ageSeconds = 0)
    {
        if (!float.IsFinite(fromDegrees) || fromDegrees is < 0 or >= 360)
            throw new ArgumentOutOfRangeException(nameof(fromDegrees));
        if (!double.IsFinite(initialPlaneMetres)) throw new ArgumentOutOfRangeException(nameof(initialPlaneMetres));
        if (!float.IsFinite(speedMetresPerSecond) || speedMetresPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(speedMetresPerSecond));
        (FromDegrees, InitialPlaneMetres, SpeedMetresPerSecond, Seed) = (fromDegrees, initialPlaneMetres, speedMetresPerSecond, seed);
        var (sine, cosine) = double.SinCosPi(fromDegrees / 180d);
        (East, South) = (-(float)sine, (float)cosine);
        Phase = (unchecked((uint)seed * 2654435761u) >> 8) * (1f / 16777216f);
        Advance(ageSeconds);
    }

    public static SquallFront Approaching(double eastMetres, double southMetres, float fromDegrees,
        float distanceMetres, float speedMetresPerSecond, int seed)
    {
        if (!float.IsFinite(distanceMetres)) throw new ArgumentOutOfRangeException(nameof(distanceMetres));
        var front = new SquallFront(fromDegrees, 0, speedMetresPerSecond, seed);
        // Anchor the curved lip itself at the requested distance, including its bend at this longitude.
        front.InitialPlaneMetres = -front.DepthMetres(eastMetres, southMetres) - distanceMetres;
        return front;
    }

    public void Advance(double seconds)
    {
        double age = AgeSeconds + seconds;
        if (!double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(InitialPlaneMetres + age * SpeedMetresPerSecond))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        AgeSeconds = age;
    }

    private double AlongKm(double eastMetres, double southMetres) =>
        (-South * eastMetres + East * southMetres) * KilometresPerMetre;

    // Also evaluated in cloud_wall_field.gdshaderinc by view rays and directional light receivers.
    private double BendMetres(double alongKm) =>
        BroadBendMetres * Math.Sin(alongKm * 0.69 + Phase * Math.Tau) +
        LocalBendMetres * Math.Sin(alongKm * 2.05 - Phase * (2 * Math.Tau));

    public double DepthMetres(double eastMetres, double southMetres)
    {
        ValidateChartPoint(eastMetres, southMetres);
        return PlaneMetres - East * eastMetres - South * southMetres + BendMetres(AlongKm(eastMetres, southMetres));
    }

    public static float Cover(double depthMetres) => Smooth(-80d, 240d, depthMetres);

    public AirReading SampleAir(AirReading air, double eastMetres, double southMetres)
    {
        ValidateChartPoint(eastMetres, southMetres);
        double planeDepth = PlaneMetres - East * eastMetres - South * southMetres;
        if (planeDepth < GustBeginsMetres - BroadBendMetres - LocalBendMetres) return air;
        double along = AlongKm(eastMetres, southMetres);
        double depth = planeDepth + BendMetres(along);
        float gust = Smooth(GustBeginsMetres, GustArrivesMetres, depth);
        if (gust == 0) return air;
        float rain = Smooth(RainBeginsMetres, RainCoreMetres, depth);
        float surge = 1f - Smooth(150d, 1900d, depth);
        double drift = Math.Tau * AnimationSeconds / AnimationPeriodSeconds;
        float rainBand = (float)(0.5 + 0.5 * Math.Sin(along * 1.8 + Phase * Math.Tau + 11 * drift));
        float outflowSpeed = 18 + 8 * surge + 3 * rainBand;
        var outflow = new WindReading(FromDegrees, Math.Max(air.Wind.Speed, outflowSpeed));
        var wind = air.BlendTo(new(outflow, air.RainRate), gust).Wind;
        return new(wind, Math.Max(air.RainRate, rain * (34 + 28 * rainBand)));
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
