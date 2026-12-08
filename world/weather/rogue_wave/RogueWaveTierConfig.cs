using Godot;
using Watcher.Domain.Voyage;

[Tool, GlobalClass]
public partial class RogueWaveTierConfig : Resource
{
    [Export] public RogueWaveTier Tier { get; set; } = RogueWaveTier.CrossSwell;
    [Export(PropertyHint.Range, "28,320,2,suffix:m")] public float MinHalfLengthMeters { get; set; } = 68f;
    [Export(PropertyHint.Range, "28,320,2,suffix:m")] public float MaxHalfLengthMeters { get; set; } = 102f;
    [Export(PropertyHint.Range, "10,80,1,suffix:m")] public float MinHalfThicknessMeters { get; set; } = 20f;
    [Export(PropertyHint.Range, "10,80,1,suffix:m")] public float MaxHalfThicknessMeters { get; set; } = 27f;
    [Export(PropertyHint.Range, "1.0,10.5,0.1,suffix:m")] public float MinHeightMeters { get; set; } = 2.4f;
    [Export(PropertyHint.Range, "1.0,10.5,0.1,suffix:m")] public float MaxHeightMeters { get; set; } = 3.3f;
    [Export(PropertyHint.Range, "0.10,0.75,0.02")] public float TroughDepthRatio { get; set; } = 0.36f;
    [Export(PropertyHint.Range, "4,26,0.5,suffix:m/s")] public float MinSpeedMetersPerSecond { get; set; } = 10.5f;
    [Export(PropertyHint.Range, "4,26,0.5,suffix:m/s")] public float MaxSpeedMetersPerSecond { get; set; } = 13.0f;
    [Export(PropertyHint.Range, "0.2,1.0,0.02")] public float MinSteepness { get; set; } = 0.62f;
    [Export(PropertyHint.Range, "0.2,1.0,0.02")] public float MaxSteepness { get; set; } = 0.78f;
    [Export(PropertyHint.Range, "1,30,0.5,suffix:s")] public float MinSpinUpSeconds { get; set; } = 4.0f;
    [Export(PropertyHint.Range, "1,30,0.5,suffix:s")] public float MaxSpinUpSeconds { get; set; } = 5.5f;
    [Export(PropertyHint.Range, "8,120,1,suffix:s")] public float MinTravelSeconds { get; set; } = 20f;
    [Export(PropertyHint.Range, "8,120,1,suffix:s")] public float MaxTravelSeconds { get; set; } = 30f;
    [Export(PropertyHint.Range, "2,30,0.5,suffix:s")] public float MinSpinDownSeconds { get; set; } = 5.0f;
    [Export(PropertyHint.Range, "2,30,0.5,suffix:s")] public float MaxSpinDownSeconds { get; set; } = 7.0f;
    [Export(PropertyHint.Range, "6,80,1,suffix:m")] public float MinimumChartDepthMeters { get; set; } = 10f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float FairSpawnWeight { get; set; } = 0.68f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float StormSpawnWeight { get; set; } = 0.32f;
    [Export(PropertyHint.Range, "0,2.5,0.05")] public float FoamIntensity { get; set; } = 1.15f;
    [Export(PropertyHint.Range, "0,2.5,0.05")] public float SprayIntensity { get; set; } = 1.05f;
    [Export(PropertyHint.Range, "0,2.0,0.05")] public float ChopIntensity { get; set; } = 1.0f;
    [Export(PropertyHint.Range, "0,1.2,0.02")] public float WaveBoost { get; set; } = 0.38f;
    [Export(PropertyHint.Range, "0,2.0,0.05")] public float HazardSeverity { get; set; } = 0.60f;
    [Export(PropertyHint.Range, "60,1200,20,suffix:m")] public float AudioRangeMeters { get; set; } = 340f;

    public RogueWaveTierSpec ToSpec() => new(
        Tier,
        new(MinHalfLengthMeters, MaxHalfLengthMeters),
        new(MinHalfThicknessMeters, MaxHalfThicknessMeters),
        new(MinHeightMeters, MaxHeightMeters),
        TroughDepthRatio,
        new(MinSpeedMetersPerSecond, MaxSpeedMetersPerSecond),
        new(MinSteepness, MaxSteepness),
        new(MinSpinUpSeconds, MaxSpinUpSeconds),
        new(MinTravelSeconds, MaxTravelSeconds),
        new(MinSpinDownSeconds, MaxSpinDownSeconds),
        MinimumChartDepthMeters,
        FairSpawnWeight,
        StormSpawnWeight,
        FoamIntensity,
        SprayIntensity,
        ChopIntensity,
        WaveBoost,
        HazardSeverity,
        AudioRangeMeters);

    public static RogueWaveTierConfig FromSpec(in RogueWaveTierSpec s) => new()
    {
        Tier = s.Tier,
        MinHalfLengthMeters = s.HalfLengthMeters.Min,
        MaxHalfLengthMeters = s.HalfLengthMeters.Max,
        MinHalfThicknessMeters = s.HalfThicknessMeters.Min,
        MaxHalfThicknessMeters = s.HalfThicknessMeters.Max,
        MinHeightMeters = s.HeightMeters.Min,
        MaxHeightMeters = s.HeightMeters.Max,
        TroughDepthRatio = s.TroughDepthRatio,
        MinSpeedMetersPerSecond = s.SpeedMetersPerSecond.Min,
        MaxSpeedMetersPerSecond = s.SpeedMetersPerSecond.Max,
        MinSteepness = s.Steepness.Min,
        MaxSteepness = s.Steepness.Max,
        MinSpinUpSeconds = s.SpinUpSeconds.Min,
        MaxSpinUpSeconds = s.SpinUpSeconds.Max,
        MinTravelSeconds = s.TravelSeconds.Min,
        MaxTravelSeconds = s.TravelSeconds.Max,
        MinSpinDownSeconds = s.SpinDownSeconds.Min,
        MaxSpinDownSeconds = s.SpinDownSeconds.Max,
        MinimumChartDepthMeters = s.MinimumChartDepthMeters,
        FairSpawnWeight = s.FairSpawnWeight,
        StormSpawnWeight = s.StormSpawnWeight,
        FoamIntensity = s.FoamIntensity,
        SprayIntensity = s.SprayIntensity,
        ChopIntensity = s.ChopIntensity,
        WaveBoost = s.WaveBoost,
        HazardSeverity = s.HazardSeverity,
        AudioRangeMeters = s.AudioRangeMeters,
    };
}
