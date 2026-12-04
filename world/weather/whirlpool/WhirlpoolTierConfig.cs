using Godot;
using System;
using Watcher.Domain.Voyage;

[Tool, GlobalClass]
public partial class WhirlpoolTierConfig : Resource
{
    [ExportGroup("Geometry")]
    [Export] public WhirlpoolTier Tier { get; set; } = WhirlpoolTier.Small;
    [Export(PropertyHint.Range, "8,400,0.5,suffix:m")] public float MinDiameterMeters { get; set; } = 16f;
    [Export(PropertyHint.Range, "8,500,0.5,suffix:m")] public float MaxDiameterMeters { get; set; } = 26f;
    [Export(PropertyHint.Range, "0.12,0.34,0.01")] public float CoreRadiusRatio { get; set; } = 0.22f;
    [Export(PropertyHint.Range, "0.3,30,0.1,suffix:m")] public float MinDepthMeters { get; set; } = 0.8f;
    [Export(PropertyHint.Range, "0.3,35,0.1,suffix:m")] public float MaxDepthMeters { get; set; } = 1.5f;
    [Export(PropertyHint.Range, "0,5,0.05,suffix:m")] public float MinRimHeightMeters { get; set; } = 0.10f;
    [Export(PropertyHint.Range, "0,6,0.05,suffix:m")] public float MaxRimHeightMeters { get; set; } = 0.22f;
    [Export(PropertyHint.Range, "3,120,0.5,suffix:m")] public float MinimumChartDepthMeters { get; set; } = 6f;

    [ExportGroup("Currents and hazards")]
    [Export(PropertyHint.Range, "0.5,25,0.1,suffix:m/s")] public float MinSwirlSpeedMps { get; set; } = 2.0f;
    [Export(PropertyHint.Range, "0.5,30,0.1,suffix:m/s")] public float MaxSwirlSpeedMps { get; set; } = 3.0f;
    [Export(PropertyHint.Range, "0.1,16,0.1,suffix:m/s")] public float MinRadialSpeedMps { get; set; } = 0.5f;
    [Export(PropertyHint.Range, "0.1,20,0.1,suffix:m/s")] public float MaxRadialSpeedMps { get; set; } = 1.0f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float HazardSeverity { get; set; } = 0.15f;

    [ExportGroup("Lifecycle and spawn")]
    [Export(PropertyHint.Range, "1,60,0.5,suffix:s")] public float MinSpinUpSeconds { get; set; } = 5f;
    [Export(PropertyHint.Range, "1,60,0.5,suffix:s")] public float MaxSpinUpSeconds { get; set; } = 7f;
    [Export(PropertyHint.Range, "10,900,1,suffix:s")] public float MinSustainSeconds { get; set; } = 45f;
    [Export(PropertyHint.Range, "10,900,1,suffix:s")] public float MaxSustainSeconds { get; set; } = 80f;
    [Export(PropertyHint.Range, "1,60,0.5,suffix:s")] public float MinSpinDownSeconds { get; set; } = 8f;
    [Export(PropertyHint.Range, "1,60,0.5,suffix:s")] public float MaxSpinDownSeconds { get; set; } = 10f;
    [Export(PropertyHint.Range, "0,5,0.01")] public float FairSpawnWeight { get; set; } = 0.58f;
    [Export(PropertyHint.Range, "0,5,0.01")] public float StormSpawnWeight { get; set; } = 0.28f;

    [ExportGroup("Visuals and audio")]
    [Export(PropertyHint.Range, "2,6,1")] public int MinimumArms { get; set; } = 2;
    [Export(PropertyHint.Range, "2,6,1")] public int MaximumArms { get; set; } = 3;
    [Export(PropertyHint.Range, "0,0.22,0.01")] public float MinEllipticity { get; set; } = 0.04f;
    [Export(PropertyHint.Range, "0,0.22,0.01")] public float MaxEllipticity { get; set; } = 0.12f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float FoamIntensity { get; set; } = 0.85f;
    [Export(PropertyHint.Range, "0,0.90,0.01")] public float WaveDamping { get; set; } = 0.56f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float MistIntensity { get; set; } = 0f;
    [Export(PropertyHint.Range, "0,48,1")] public int DebrisCount { get; set; } = 6;
    [Export(PropertyHint.Range, "30,1800,5,suffix:m")] public float AudioRangeMeters { get; set; } = 120f;

    public WhirlpoolTierSpec ToSpec()
    {
        var spec = new WhirlpoolTierSpec(
            Tier,
            new(MinDiameterMeters, MaxDiameterMeters),
            CoreRadiusRatio,
            new(MinDepthMeters, MaxDepthMeters),
            new(MinRimHeightMeters, MaxRimHeightMeters),
            MinimumChartDepthMeters,
            new(MinSwirlSpeedMps, MaxSwirlSpeedMps),
            new(MinRadialSpeedMps, MaxRadialSpeedMps),
            new(MinSpinUpSeconds, MaxSpinUpSeconds),
            new(MinSustainSeconds, MaxSustainSeconds),
            new(MinSpinDownSeconds, MaxSpinDownSeconds),
            FairSpawnWeight,
            StormSpawnWeight,
            MinimumArms,
            MaximumArms,
            new(MinEllipticity, MaxEllipticity),
            FoamIntensity,
            WaveDamping,
            MistIntensity,
            DebrisCount,
            AudioRangeMeters,
            HazardSeverity);
        spec.Validate();
        return spec;
    }

    public static WhirlpoolTierConfig FromSpec(in WhirlpoolTierSpec spec)
    {
        spec.Validate();
        return new WhirlpoolTierConfig
        {
            Tier = spec.Tier,
            MinDiameterMeters = spec.DiameterMeters.Min,
            MaxDiameterMeters = spec.DiameterMeters.Max,
            CoreRadiusRatio = spec.CoreRadiusRatio,
            MinDepthMeters = spec.DepthMeters.Min,
            MaxDepthMeters = spec.DepthMeters.Max,
            MinRimHeightMeters = spec.RimHeightMeters.Min,
            MaxRimHeightMeters = spec.RimHeightMeters.Max,
            MinimumChartDepthMeters = spec.MinimumChartDepthMeters,
            MinSwirlSpeedMps = spec.SwirlSpeedMps.Min,
            MaxSwirlSpeedMps = spec.SwirlSpeedMps.Max,
            MinRadialSpeedMps = spec.RadialSpeedMps.Min,
            MaxRadialSpeedMps = spec.RadialSpeedMps.Max,
            HazardSeverity = spec.HazardSeverity,
            MinSpinUpSeconds = spec.SpinUpSeconds.Min,
            MaxSpinUpSeconds = spec.SpinUpSeconds.Max,
            MinSustainSeconds = spec.SustainSeconds.Min,
            MaxSustainSeconds = spec.SustainSeconds.Max,
            MinSpinDownSeconds = spec.SpinDownSeconds.Min,
            MaxSpinDownSeconds = spec.SpinDownSeconds.Max,
            FairSpawnWeight = spec.FairSpawnWeight,
            StormSpawnWeight = spec.StormSpawnWeight,
            MinimumArms = spec.MinimumArms,
            MaximumArms = spec.MaximumArms,
            MinEllipticity = spec.Ellipticity.Min,
            MaxEllipticity = spec.Ellipticity.Max,
            FoamIntensity = spec.FoamIntensity,
            WaveDamping = spec.WaveDamping,
            MistIntensity = spec.MistIntensity,
            DebrisCount = spec.DebrisCount,
            AudioRangeMeters = spec.AudioRangeMeters,
        };
    }
}
