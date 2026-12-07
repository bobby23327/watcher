using System;

namespace Watcher.Domain.Voyage;

public enum RogueWaveTier
{
    CrossSwell = 0,
    FreakWave = 1,
    MonsterWall = 2,
}

public readonly record struct RogueWaveTierSpec(
    RogueWaveTier Tier,
    FloatRange HalfLengthMeters,
    FloatRange HalfThicknessMeters,
    FloatRange HeightMeters,
    float TroughDepthRatio,
    FloatRange SpeedMetersPerSecond,
    FloatRange Steepness,
    FloatRange SpinUpSeconds,
    FloatRange TravelSeconds,
    FloatRange SpinDownSeconds,
    float MinimumChartDepthMeters,
    float FairSpawnWeight,
    float StormSpawnWeight,
    float FoamIntensity,
    float SprayIntensity,
    float ChopIntensity,
    float WaveBoost,
    float HazardSeverity,
    float AudioRangeMeters)
{
    public void Validate()
    {
        if (!Enum.IsDefined(Tier)) throw new ArgumentOutOfRangeException(nameof(Tier));
        HalfLengthMeters.Validate(nameof(HalfLengthMeters), 28f, 320f);
        HalfThicknessMeters.Validate(nameof(HalfThicknessMeters), 10f, 80f);
        HeightMeters.Validate(nameof(HeightMeters), 1.0f, 10.5f);
        Require(TroughDepthRatio is >= 0.1f and <= 0.75f, nameof(TroughDepthRatio));
        SpeedMetersPerSecond.Validate(nameof(SpeedMetersPerSecond), 4f, 26f);
        Steepness.Validate(nameof(Steepness), 0.2f, 1f);
        SpinUpSeconds.Validate(nameof(SpinUpSeconds), 1f, 30f);
        TravelSeconds.Validate(nameof(TravelSeconds), 8f, 120f);
        SpinDownSeconds.Validate(nameof(SpinDownSeconds), 2f, 30f);
        Require(float.IsFinite(MinimumChartDepthMeters) && MinimumChartDepthMeters >= 6f, nameof(MinimumChartDepthMeters));
        Require(float.IsFinite(FairSpawnWeight) && FairSpawnWeight >= 0f, nameof(FairSpawnWeight));
        Require(float.IsFinite(StormSpawnWeight) && StormSpawnWeight >= 0f, nameof(StormSpawnWeight));
        Require(FoamIntensity is >= 0f and <= 2.5f, nameof(FoamIntensity));
        Require(SprayIntensity is >= 0f and <= 2.5f, nameof(SprayIntensity));
        Require(ChopIntensity is >= 0f and <= 2.0f, nameof(ChopIntensity));
        Require(WaveBoost is >= 0f and <= 1.2f, nameof(WaveBoost));
        Require(HazardSeverity is >= 0f and <= 2.0f, nameof(HazardSeverity));
        Require(float.IsFinite(AudioRangeMeters) && AudioRangeMeters >= 60f, nameof(AudioRangeMeters));
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public readonly record struct RogueWaveSettings(
    bool Enabled,
    int MaxActiveSlots,
    FloatRange SpawnIntervalSeconds,
    float BaseSpawnChance,
    float StormSpawnChance,
    float MinSpawnDistanceMeters,
    float MaxSpawnDistanceMeters,
    float CrossAngleMinDegrees,
    float CrossAngleMaxDegrees,
    float DespawnDistanceMeters,
    float ShorelineClearanceMeters,
    float BerthClearanceMeters,
    float ObstacleClearanceMeters,
    float HeightMultiplier,
    float FoamMultiplier,
    float SprayMultiplier,
    float ChopMultiplier,
    RogueWaveTierSpec CrossSwell,
    RogueWaveTierSpec FreakWave,
    RogueWaveTierSpec MonsterWall)
{
    public const int HardSlotLimit = 2;

    public bool CanSpawnGameplay(int activeSlots) => Enabled && activeSlots < MaxActiveSlots;

    public static RogueWaveSettings Default { get; } = new(
        Enabled: true,
        MaxActiveSlots: 2,
        SpawnIntervalSeconds: new(22f, 44f),
        BaseSpawnChance: 0.45f,
        StormSpawnChance: 0.88f,
        MinSpawnDistanceMeters: 145f,
        MaxSpawnDistanceMeters: 235f,
        CrossAngleMinDegrees: 35f,
        CrossAngleMaxDegrees: 88f,
        DespawnDistanceMeters: 620f,
        ShorelineClearanceMeters: 38f,
        BerthClearanceMeters: 95f,
        ObstacleClearanceMeters: 28f,
        HeightMultiplier: 1f,
        FoamMultiplier: 1f,
        SprayMultiplier: 1f,
        ChopMultiplier: 1f,
        CrossSwell: new(
            RogueWaveTier.CrossSwell,
            HalfLengthMeters: new(68f, 102f),
            HalfThicknessMeters: new(20f, 27f),
            HeightMeters: new(2.4f, 3.3f),
            TroughDepthRatio: 0.36f,
            SpeedMetersPerSecond: new(10.5f, 13.0f),
            Steepness: new(0.62f, 0.78f),
            SpinUpSeconds: new(4.0f, 5.5f),
            TravelSeconds: new(20f, 30f),
            SpinDownSeconds: new(5.0f, 7.0f),
            MinimumChartDepthMeters: 10f,
            FairSpawnWeight: 0.68f,
            StormSpawnWeight: 0.32f,
            FoamIntensity: 1.15f,
            SprayIntensity: 1.05f,
            ChopIntensity: 1.00f,
            WaveBoost: 0.38f,
            HazardSeverity: 0.60f,
            AudioRangeMeters: 340f),
        FreakWave: new(
            RogueWaveTier.FreakWave,
            HalfLengthMeters: new(92f, 136f),
            HalfThicknessMeters: new(24f, 32f),
            HeightMeters: new(3.5f, 4.7f),
            TroughDepthRatio: 0.44f,
            SpeedMetersPerSecond: new(12.2f, 15.0f),
            Steepness: new(0.76f, 0.90f),
            SpinUpSeconds: new(4.5f, 6.0f),
            TravelSeconds: new(24f, 36f),
            SpinDownSeconds: new(6.0f, 8.0f),
            MinimumChartDepthMeters: 14f,
            FairSpawnWeight: 0.28f,
            StormSpawnWeight: 0.48f,
            FoamIntensity: 1.45f,
            SprayIntensity: 1.40f,
            ChopIntensity: 1.25f,
            WaveBoost: 0.50f,
            HazardSeverity: 1.00f,
            AudioRangeMeters: 480f),
        MonsterWall: new(
            RogueWaveTier.MonsterWall,
            HalfLengthMeters: new(125f, 175f),
            HalfThicknessMeters: new(28f, 38f),
            HeightMeters: new(4.8f, 6.1f),
            TroughDepthRatio: 0.50f,
            SpeedMetersPerSecond: new(13.8f, 16.5f),
            Steepness: new(0.84f, 0.96f),
            SpinUpSeconds: new(5.5f, 7.5f),
            TravelSeconds: new(28f, 42f),
            SpinDownSeconds: new(7.0f, 9.5f),
            MinimumChartDepthMeters: 20f,
            FairSpawnWeight: 0.04f,
            StormSpawnWeight: 0.20f,
            FoamIntensity: 1.75f,
            SprayIntensity: 1.75f,
            ChopIntensity: 1.45f,
            WaveBoost: 0.62f,
            HazardSeverity: 1.40f,
            AudioRangeMeters: 640f));

    public RogueWaveTierSpec Tier(RogueWaveTier tier) => tier switch
    {
        RogueWaveTier.CrossSwell => CrossSwell,
        RogueWaveTier.FreakWave => FreakWave,
        RogueWaveTier.MonsterWall => MonsterWall,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    public RogueWaveTier ChooseTier(double unitRandom, float stormWeight)
    {
        float storm = Math.Clamp(stormWeight, 0f, 1f);
        float w0 = Lerp(CrossSwell.FairSpawnWeight, CrossSwell.StormSpawnWeight, storm);
        float w1 = Lerp(FreakWave.FairSpawnWeight, FreakWave.StormSpawnWeight, storm);
        float w2 = Lerp(MonsterWall.FairSpawnWeight, MonsterWall.StormSpawnWeight, storm);
        float total = w0 + w1 + w2;
        if (total <= 0f) return RogueWaveTier.CrossSwell;
        float pick = (float)Math.Clamp(unitRandom, 0d, 0.999999d) * total;
        if (pick < w0) return RogueWaveTier.CrossSwell;
        if (pick < w0 + w1) return RogueWaveTier.FreakWave;
        return RogueWaveTier.MonsterWall;
    }

    public void Validate()
    {
        Require(MaxActiveSlots is >= 1 and <= HardSlotLimit, nameof(MaxActiveSlots));
        SpawnIntervalSeconds.Validate(nameof(SpawnIntervalSeconds), 2f, 300f);
        Require(BaseSpawnChance is >= 0f and <= 1f, nameof(BaseSpawnChance));
        Require(StormSpawnChance is >= 0f and <= 1f, nameof(StormSpawnChance));
        Require(float.IsFinite(MinSpawnDistanceMeters) && MinSpawnDistanceMeters >= 50f, nameof(MinSpawnDistanceMeters));
        Require(float.IsFinite(MaxSpawnDistanceMeters) && MaxSpawnDistanceMeters > MinSpawnDistanceMeters, nameof(MaxSpawnDistanceMeters));
        Require(CrossAngleMinDegrees is >= 0f and <= 90f, nameof(CrossAngleMinDegrees));
        Require(CrossAngleMaxDegrees >= CrossAngleMinDegrees && CrossAngleMaxDegrees <= 135f, nameof(CrossAngleMaxDegrees));
        Require(float.IsFinite(DespawnDistanceMeters) && DespawnDistanceMeters > MaxSpawnDistanceMeters, nameof(DespawnDistanceMeters));
        Require(float.IsFinite(ShorelineClearanceMeters) && ShorelineClearanceMeters >= 6f, nameof(ShorelineClearanceMeters));
        Require(float.IsFinite(BerthClearanceMeters) && BerthClearanceMeters >= 20f, nameof(BerthClearanceMeters));
        Require(float.IsFinite(ObstacleClearanceMeters) && ObstacleClearanceMeters >= 4f, nameof(ObstacleClearanceMeters));
        Require(HeightMultiplier is >= 0f and <= 2f, nameof(HeightMultiplier));
        Require(FoamMultiplier is >= 0f and <= 2.5f, nameof(FoamMultiplier));
        Require(SprayMultiplier is >= 0f and <= 2.5f, nameof(SprayMultiplier));
        Require(ChopMultiplier is >= 0f and <= 2f, nameof(ChopMultiplier));
        ValidateTier(CrossSwell);
        ValidateTier(FreakWave);
        ValidateTier(MonsterWall);
    }

    private void ValidateTier(RogueWaveTierSpec tier)
    {
        tier.Validate();
        Require(tier.FoamIntensity * FoamMultiplier <= RogueWaveSlot.MaxFoamIntensity, nameof(FoamMultiplier));
        Require(tier.SprayIntensity * SprayMultiplier <= RogueWaveSlot.MaxSprayIntensity, nameof(SprayMultiplier));
        Require(tier.ChopIntensity * ChopMultiplier <= RogueWaveSlot.MaxChopIntensity, nameof(ChopMultiplier));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}
