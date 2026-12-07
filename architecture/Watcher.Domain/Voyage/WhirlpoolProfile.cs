using System;

namespace Watcher.Domain.Voyage;

public enum WhirlpoolTier
{
    Small = 0,
    Medium = 1,
    Large = 2,
    ExtraLarge = 3,
}

public readonly record struct FloatRange(float Min, float Max)
{
    public void Validate(string name, float lowerBound = float.NegativeInfinity, float upperBound = float.PositiveInfinity)
    {
        if (!float.IsFinite(Min) || !float.IsFinite(Max) || Min > Max || Min < lowerBound || Max > upperBound)
            throw new ArgumentOutOfRangeException(name);
    }

    public float Sample(double unitRandom) => Min + (Max - Min) * (float)Math.Clamp(unitRandom, 0d, 1d);
}

public readonly record struct WhirlpoolTierSpec(
    WhirlpoolTier Tier,
    FloatRange DiameterMeters,
    float CoreRadiusRatio,
    FloatRange DepthMeters,
    FloatRange RimHeightMeters,
    float MinimumChartDepthMeters,
    FloatRange SwirlSpeedMps,
    FloatRange RadialSpeedMps,
    FloatRange SpinUpSeconds,
    FloatRange SustainSeconds,
    FloatRange SpinDownSeconds,
    float FairSpawnWeight,
    float StormSpawnWeight,
    int MinimumArms,
    int MaximumArms,
    FloatRange Ellipticity,
    float FoamIntensity,
    float WaveDamping,
    float MistIntensity,
    int DebrisCount,
    float AudioRangeMeters,
    float HazardSeverity)
{
    public void Validate()
    {
        if (!Enum.IsDefined(Tier)) throw new ArgumentOutOfRangeException(nameof(Tier));
        DiameterMeters.Validate(nameof(DiameterMeters), 6f, 600f);
        Require(CoreRadiusRatio is >= 0.12f and <= 0.34f, nameof(CoreRadiusRatio));
        DepthMeters.Validate(nameof(DepthMeters), 0.2f, 35f);
        RimHeightMeters.Validate(nameof(RimHeightMeters), 0f, 6f);
        Require(float.IsFinite(MinimumChartDepthMeters) && MinimumChartDepthMeters > DepthMeters.Max,
            nameof(MinimumChartDepthMeters));
        SwirlSpeedMps.Validate(nameof(SwirlSpeedMps), 0.5f, 30f);
        RadialSpeedMps.Validate(nameof(RadialSpeedMps), 0.1f, 20f);
        SpinUpSeconds.Validate(nameof(SpinUpSeconds), 1f, 60f);
        SustainSeconds.Validate(nameof(SustainSeconds), 10f, 900f);
        SpinDownSeconds.Validate(nameof(SpinDownSeconds), 1f, 60f);
        Require(float.IsFinite(FairSpawnWeight) && FairSpawnWeight >= 0f, nameof(FairSpawnWeight));
        Require(float.IsFinite(StormSpawnWeight) && StormSpawnWeight >= 0f, nameof(StormSpawnWeight));
        Require(MinimumArms is >= 2 and <= 6 && MaximumArms >= MinimumArms && MaximumArms <= 6, nameof(MinimumArms));
        Ellipticity.Validate(nameof(Ellipticity), 0f, 0.22f);
        Require(FoamIntensity is >= 0f and <= 2f, nameof(FoamIntensity));
        Require(WaveDamping is >= 0f and <= 0.90f, nameof(WaveDamping));
        Require(MistIntensity is >= 0f and <= 2f, nameof(MistIntensity));
        Require(DebrisCount is >= 0 and <= 48, nameof(DebrisCount));
        Require(float.IsFinite(AudioRangeMeters) && AudioRangeMeters >= 30f, nameof(AudioRangeMeters));
        Require(HazardSeverity is >= 0f and <= 2f, nameof(HazardSeverity));
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public readonly record struct WhirlpoolSettings(
    bool Enabled,
    int MaxActiveSlots,
    int MaxMajorActive,
    float SpawnCheckIntervalSeconds,
    float BaseSpawnChance,
    float StormSpawnChance,
    float ClusterChance,
    float MinSpawnDistanceMeters,
    float MaxSpawnDistanceMeters,
    float PlayerStandoffMeters,
    float DespawnDistanceMeters,
    float ShorelineClearanceMeters,
    float BerthClearanceMeters,
    float ObstacleClearanceMeters,
    float PairSeparationMeters,
    float DriftSpeedMetersPerSecond,
    float StrengthMultiplier,
    float DepthMultiplier,
    float FlowMultiplier,
    float FoamMultiplier,
    WhirlpoolTierSpec Small,
    WhirlpoolTierSpec Medium,
    WhirlpoolTierSpec Large,
    WhirlpoolTierSpec ExtraLarge)
{
    public const int HardSlotLimit = 8;
    public float MistIntensityMultiplier { get; init; } = 1f;

    public static WhirlpoolSettings Default { get; } = new(
        Enabled: true,
        MaxActiveSlots: 6,
        MaxMajorActive: 1,
        SpawnCheckIntervalSeconds: 9.5f,
        BaseSpawnChance: 0.42f,
        StormSpawnChance: 0.72f,
        ClusterChance: 0.18f,
        MinSpawnDistanceMeters: 160f,
        MaxSpawnDistanceMeters: 680f,
        PlayerStandoffMeters: 75f,
        DespawnDistanceMeters: 1350f,
        ShorelineClearanceMeters: 28f,
        BerthClearanceMeters: 80f,
        ObstacleClearanceMeters: 32f,
        PairSeparationMeters: 16f,
        DriftSpeedMetersPerSecond: 0.35f,
        StrengthMultiplier: 1f,
        DepthMultiplier: 1f,
        FlowMultiplier: 1f,
        FoamMultiplier: 1f,
        Small: new(
            WhirlpoolTier.Small, new(16f, 26f), 0.32f, new(2.0f, 3.5f), new(0.08f, 0.18f),
            MinimumChartDepthMeters: 7f, new(2.0f, 3.0f), new(0.5f, 1.0f),
            new(5f, 7f), new(45f, 80f), new(8f, 10f),
            FairSpawnWeight: 0.58f, StormSpawnWeight: 0.28f,
            MinimumArms: 2, MaximumArms: 3, new(0.04f, 0.12f),
            FoamIntensity: 0.88f, WaveDamping: 0.68f, MistIntensity: 0.20f, DebrisCount: 6,
            AudioRangeMeters: 120f, HazardSeverity: 0.15f),
        Medium: new(
            WhirlpoolTier.Medium, new(38f, 60f), 0.32f, new(5.2f, 8.5f), new(0.18f, 0.38f),
            MinimumChartDepthMeters: 14f, new(4.0f, 6.0f), new(1.4f, 2.5f),
            new(6f, 9f), new(65f, 120f), new(10f, 12f),
            FairSpawnWeight: 0.30f, StormSpawnWeight: 0.34f,
            MinimumArms: 3, MaximumArms: 4, new(0.05f, 0.14f),
            FoamIntensity: 1.00f, WaveDamping: 0.76f, MistIntensity: 0.38f, DebrisCount: 12,
            AudioRangeMeters: 260f, HazardSeverity: 0.45f),
        Large: new(
            WhirlpoolTier.Large, new(85f, 130f), 0.31f, new(12.5f, 19.0f), new(0.35f, 0.72f),
            MinimumChartDepthMeters: 24f, new(7.0f, 9.0f), new(3.0f, 5.0f),
            new(8f, 11f), new(120f, 190f), new(12f, 14f),
            FairSpawnWeight: 0.10f, StormSpawnWeight: 0.25f,
            MinimumArms: 3, MaximumArms: 5, new(0.04f, 0.12f),
            FoamIntensity: 1.12f, WaveDamping: 0.82f, MistIntensity: 0.64f, DebrisCount: 18,
            AudioRangeMeters: 520f, HazardSeverity: 0.85f),
        ExtraLarge: new(
            WhirlpoolTier.ExtraLarge, new(180f, 280f), 0.30f, new(22.0f, 32.0f), new(0.60f, 1.15f),
            MinimumChartDepthMeters: 36f, new(10.0f, 13.5f), new(5.8f, 9.2f),
            new(10f, 12f), new(160f, 240f), new(13f, 15f),
            FairSpawnWeight: 0.02f, StormSpawnWeight: 0.13f,
            MinimumArms: 4, MaximumArms: 5, new(0.03f, 0.10f),
            FoamIntensity: 1.22f, WaveDamping: 0.86f, MistIntensity: 0.90f, DebrisCount: 28,
            AudioRangeMeters: 950f, HazardSeverity: 1.25f));

    public WhirlpoolTierSpec Tier(WhirlpoolTier tier) => tier switch
    {
        WhirlpoolTier.Small => Small,
        WhirlpoolTier.Medium => Medium,
        WhirlpoolTier.Large => Large,
        WhirlpoolTier.ExtraLarge => ExtraLarge,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    public static bool IsMajor(WhirlpoolTier tier) => tier is WhirlpoolTier.Large or WhirlpoolTier.ExtraLarge;

    public bool CanSpawnGameplay(WhirlpoolTier tier, int activeSlots, int activeMajor) =>
        Enabled && activeSlots < MaxActiveSlots && (!IsMajor(tier) || activeMajor < MaxMajorActive);

    public WhirlpoolTier ChooseTier(double unitRandom, float stormWeight, bool allowMajor)
    {
        float clampedStorm = Math.Clamp(stormWeight, 0f, 1f);
        float w0 = Lerp(Small.FairSpawnWeight, Small.StormSpawnWeight, clampedStorm);
        float w1 = Lerp(Medium.FairSpawnWeight, Medium.StormSpawnWeight, clampedStorm);
        float w2 = allowMajor ? Lerp(Large.FairSpawnWeight, Large.StormSpawnWeight, clampedStorm) : 0f;
        float w3 = allowMajor ? Lerp(ExtraLarge.FairSpawnWeight, ExtraLarge.StormSpawnWeight, clampedStorm) : 0f;
        float total = w0 + w1 + w2 + w3;
        if (total <= 0f) return WhirlpoolTier.Small;
        float pick = (float)Math.Clamp(unitRandom, 0d, 0.999999d) * total;
        if (pick < w0) return WhirlpoolTier.Small;
        if (pick < w0 + w1) return WhirlpoolTier.Medium;
        if (pick < w0 + w1 + w2) return WhirlpoolTier.Large;
        return WhirlpoolTier.ExtraLarge;
    }

    public void Validate()
    {
        Require(MaxActiveSlots is >= 1 and <= HardSlotLimit, nameof(MaxActiveSlots));
        Require(MaxMajorActive is >= 0 and <= HardSlotLimit, nameof(MaxMajorActive));
        Require(float.IsFinite(SpawnCheckIntervalSeconds) && SpawnCheckIntervalSeconds >= 1f, nameof(SpawnCheckIntervalSeconds));
        Require(BaseSpawnChance is >= 0f and <= 1f, nameof(BaseSpawnChance));
        Require(StormSpawnChance is >= 0f and <= 1f, nameof(StormSpawnChance));
        Require(ClusterChance is >= 0f and <= 1f, nameof(ClusterChance));
        Require(float.IsFinite(MinSpawnDistanceMeters) && MinSpawnDistanceMeters >= 40f, nameof(MinSpawnDistanceMeters));
        Require(float.IsFinite(MaxSpawnDistanceMeters) && MaxSpawnDistanceMeters > MinSpawnDistanceMeters, nameof(MaxSpawnDistanceMeters));
        Require(float.IsFinite(PlayerStandoffMeters) && PlayerStandoffMeters >= 20f, nameof(PlayerStandoffMeters));
        Require(float.IsFinite(DespawnDistanceMeters) && DespawnDistanceMeters > MaxSpawnDistanceMeters, nameof(DespawnDistanceMeters));
        Require(float.IsFinite(ShorelineClearanceMeters) && ShorelineClearanceMeters >= 4f, nameof(ShorelineClearanceMeters));
        Require(float.IsFinite(BerthClearanceMeters) && BerthClearanceMeters >= 20f, nameof(BerthClearanceMeters));
        Require(float.IsFinite(ObstacleClearanceMeters) && ObstacleClearanceMeters >= 4f, nameof(ObstacleClearanceMeters));
        Require(float.IsFinite(PairSeparationMeters) && PairSeparationMeters >= 4f, nameof(PairSeparationMeters));
        Require(float.IsFinite(DriftSpeedMetersPerSecond) && DriftSpeedMetersPerSecond >= 0f, nameof(DriftSpeedMetersPerSecond));
        Require(StrengthMultiplier is >= 0f and <= 2f, nameof(StrengthMultiplier));
        Require(DepthMultiplier is >= 0f and <= 2f, nameof(DepthMultiplier));
        Require(FlowMultiplier is >= 0f and <= 2f, nameof(FlowMultiplier));
        Require(FoamMultiplier is >= 0f and <= 2f, nameof(FoamMultiplier));
        Require(MistIntensityMultiplier is >= 0f and <= 2f, nameof(MistIntensityMultiplier));
        ValidateTier(Small);
        ValidateTier(Medium);
        ValidateTier(Large);
        ValidateTier(ExtraLarge);
    }

    private void ValidateTier(WhirlpoolTierSpec tier)
    {
        tier.Validate();
        Require(tier.FoamIntensity * FoamMultiplier <= WhirlpoolSlot.MaxFoamIntensity, nameof(FoamMultiplier));
        Require(tier.MistIntensity * MistIntensityMultiplier <= WhirlpoolSlot.MaxMistIntensity,
            nameof(MistIntensityMultiplier));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}
