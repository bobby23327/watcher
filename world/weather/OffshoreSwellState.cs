using Godot;
using System;

internal readonly record struct SwellSource(Vector2 Heading, float PeakPeriodSeconds, float SignificantHeightMeters,
    float SpreadPower)
{
    internal const float MinimumPeriodSeconds = 5f;
    internal const float MaximumPeriodSeconds = 14f;
    private const float SignificantHeightToRms = 0.25f;

    public Vector2 Heading { get; } = RequireHeading(Heading);
    public float PeakPeriodSeconds { get; } = RequirePeriod(PeakPeriodSeconds);
    public float SignificantHeightMeters { get; } = RequireNonNegative(SignificantHeightMeters, nameof(SignificantHeightMeters));
    public float SpreadPower { get; } = RequireNonNegative(SpreadPower, nameof(SpreadPower));
    internal float PeakLengthMeters => DeepWaterLength(PeakPeriodSeconds);
    internal float RmsMeters => SignificantHeightMeters * SignificantHeightToRms;

    internal static SwellSource FromBearing(float fromDegrees, float periodSeconds, float heightMeters, float spreadPower) =>
        new(new HorizontalWind(fromDegrees, 0f).Heading, periodSeconds, heightMeters, spreadPower);

    internal static float LengthForPeriod(float periodSeconds) => DeepWaterLength(RequirePeriod(periodSeconds));

    internal void Validate()
    {
        RequireHeading(Heading);
        RequirePeriod(PeakPeriodSeconds);
        RequireNonNegative(SignificantHeightMeters, nameof(SignificantHeightMeters));
        RequireNonNegative(SpreadPower, nameof(SpreadPower));
    }

    internal SwellSource BlendTo(SwellSource target, float weight)
    {
        var heading = Heading.Rotated(Heading.AngleTo(target.Heading) * weight).Normalized();
        double from = SignificantHeightMeters;
        double to = target.SignificantHeightMeters;
        float height = (float)Math.Sqrt(from * from * (1.0 - weight) + to * to * weight);
        return new(heading, Mathf.Lerp(PeakPeriodSeconds, target.PeakPeriodSeconds, weight), height,
            Mathf.Lerp(SpreadPower, target.SpreadPower, weight));
    }

    private static float DeepWaterLength(float periodSeconds) => FftSeaSpectrum.Gravity * periodSeconds * periodSeconds / Mathf.Tau;

    private static Vector2 RequireHeading(Vector2 heading)
    {
        if (!heading.IsFinite() || !heading.IsNormalized())
            throw new ArgumentOutOfRangeException(nameof(Heading), heading, "Swell requires a unit world XZ propagation heading.");
        return heading;
    }

    private static float RequirePeriod(float periodSeconds)
    {
        if (!float.IsFinite(periodSeconds) || periodSeconds is < MinimumPeriodSeconds or > MaximumPeriodSeconds)
            throw new ArgumentOutOfRangeException(nameof(PeakPeriodSeconds), periodSeconds,
                $"Swell peak period must be between {MinimumPeriodSeconds} and {MaximumPeriodSeconds} seconds.");
        return periodSeconds;
    }

    private static float RequireNonNegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(name, value, "Swell parameters must be finite and non-negative.");
        return value;
    }
}

internal readonly record struct OffshoreSwellState(SwellSource Primary, SwellSource Secondary)
{
    internal const float FairPrimaryFromDegrees = 198.5f;
    internal const float FairSecondaryFromDegrees = 274f;
    internal static OffshoreSwellState Fair { get; } = new(
        SwellSource.FromBearing(FairPrimaryFromDegrees, 8.8f, 3.16f, 38f),
        SwellSource.FromBearing(FairSecondaryFromDegrees, 7.2f, 1.24f, 24f));
    internal static OffshoreSwellState Storm { get; } = new(
        SwellSource.FromBearing(212.8f, 10.2f, 7.40f, 38f),
        SwellSource.FromBearing(265f, 8.2f, 3.48f, 24f));
    internal static OffshoreSwellState Calm { get; } = new(WithoutEnergy(Fair.Primary), WithoutEnergy(Fair.Secondary));

    public SwellSource Primary { get; } = RequireSource(Primary);
    public SwellSource Secondary { get; } = RequireSource(Secondary);
    internal float RmsMeters => float.Hypot(Primary.RmsMeters, Secondary.RmsMeters);

    internal void Validate()
    {
        Primary.Validate();
        Secondary.Validate();
    }

    internal OffshoreSwellState BlendTo(OffshoreSwellState target, float weight)
    {
        if (!float.IsFinite(weight) || weight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(weight));
        if (weight == 0f) return this;
        if (weight == 1f) return target;
        return new(Primary.BlendTo(target.Primary, weight), Secondary.BlendTo(target.Secondary, weight));
    }

    private static SwellSource RequireSource(SwellSource source)
    {
        source.Validate();
        return source;
    }

    private static SwellSource WithoutEnergy(SwellSource source) =>
        new(source.Heading, source.PeakPeriodSeconds, 0f, source.SpreadPower);
}
