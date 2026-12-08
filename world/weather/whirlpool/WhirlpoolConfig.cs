using Godot;
using System;
using Watcher.Domain.Voyage;

[Tool, GlobalClass]
public partial class WhirlpoolConfig : Resource
{
    public const string DefaultResourcePath = "res://world/weather/whirlpool/voyage_whirlpools.tres";

    [ExportGroup("Spawning and limits")]
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "1,8,1")] public int MaxActiveSlots { get; set; } = 6;
    [Export(PropertyHint.Range, "0,8,1")] public int MaxMajorActive { get; set; } = 1;
    [Export(PropertyHint.Range, "1,60,0.5,suffix:s")] public float SpawnCheckIntervalSeconds { get; set; } = 9.5f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float BaseSpawnChance { get; set; } = 0.42f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float StormSpawnChance { get; set; } = 0.72f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ClusterChance { get; set; } = 0.18f;
    [Export(PropertyHint.Range, "40,600,5,suffix:m")] public float MinSpawnDistanceMeters { get; set; } = 160f;
    [Export(PropertyHint.Range, "120,1200,10,suffix:m")] public float MaxSpawnDistanceMeters { get; set; } = 680f;
    [Export(PropertyHint.Range, "20,300,5,suffix:m")] public float PlayerStandoffMeters { get; set; } = 75f;
    [Export(PropertyHint.Range, "400,2400,25,suffix:m")] public float DespawnDistanceMeters { get; set; } = 1350f;

    [ExportGroup("Clearances and motion")]
    [Export(PropertyHint.Range, "4,160,2,suffix:m")] public float ShorelineClearanceMeters { get; set; } = 28f;
    [Export(PropertyHint.Range, "20,250,5,suffix:m")] public float BerthClearanceMeters { get; set; } = 80f;
    [Export(PropertyHint.Range, "4,160,2,suffix:m")] public float ObstacleClearanceMeters { get; set; } = 32f;
    [Export(PropertyHint.Range, "4,120,2,suffix:m")] public float PairSeparationMeters { get; set; } = 16f;
    [Export(PropertyHint.Range, "0,3,0.05,suffix:m/s")] public float DriftSpeedMetersPerSecond { get; set; } = 0.35f;

    [ExportGroup("Global tuning multipliers")]
    [Export(PropertyHint.Range, "0,2,0.05")] public float StrengthMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float DepthMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float FlowMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float FoamMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float TurquoiseScatterIntensity { get; set; } = 1.0f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float EyeDarkeningIntensity { get; set; } = 1.0f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float MistIntensityMultiplier { get; set; } = 1.0f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float DebrisDensityMultiplier { get; set; } = 1.0f;

    [ExportGroup("Size tiers")]
    [Export] public WhirlpoolTierConfig Small { get; set; }
    [Export] public WhirlpoolTierConfig Medium { get; set; }
    [Export] public WhirlpoolTierConfig Large { get; set; }
    [Export] public WhirlpoolTierConfig ExtraLarge { get; set; }

    public Vector4 OpticalParameters() => new(
        FoamMultiplier,
        TurquoiseScatterIntensity,
        EyeDarkeningIntensity,
        1f);

    public WhirlpoolSettings ToSettings()
    {
        var defaults = WhirlpoolSettings.Default;
        var settings = new WhirlpoolSettings(
            Enabled,
            MaxActiveSlots,
            MaxMajorActive,
            SpawnCheckIntervalSeconds,
            BaseSpawnChance,
            StormSpawnChance,
            ClusterChance,
            MinSpawnDistanceMeters,
            MaxSpawnDistanceMeters,
            PlayerStandoffMeters,
            DespawnDistanceMeters,
            ShorelineClearanceMeters,
            BerthClearanceMeters,
            ObstacleClearanceMeters,
            PairSeparationMeters,
            DriftSpeedMetersPerSecond,
            StrengthMultiplier,
            DepthMultiplier,
            FlowMultiplier,
            FoamMultiplier,
            Small != null ? Small.ToSpec() : defaults.Small,
            Medium != null ? Medium.ToSpec() : defaults.Medium,
            Large != null ? Large.ToSpec() : defaults.Large,
            ExtraLarge != null ? ExtraLarge.ToSpec() : defaults.ExtraLarge)
        {
            MistIntensityMultiplier = MistIntensityMultiplier,
        };
        settings.Validate();
        ValidateExtras();
        return settings;
    }

    private void ValidateExtras()
    {
        Range(TurquoiseScatterIntensity, 0f, 2f, nameof(TurquoiseScatterIntensity));
        Range(EyeDarkeningIntensity, 0f, 2f, nameof(EyeDarkeningIntensity));
        Range(DebrisDensityMultiplier, 0f, 2f, nameof(DebrisDensityMultiplier));
    }

    private static void Range(float value, float min, float max, string name)
    {
        if (!float.IsFinite(value) || value < min || value > max) throw new ArgumentOutOfRangeException(name);
    }

    public static WhirlpoolConfig LoadDefault()
    {
        if (ResourceLoader.Exists(DefaultResourcePath))
        {
            var loaded = ResourceLoader.Load<WhirlpoolConfig>(DefaultResourcePath);
            if (loaded != null) return (WhirlpoolConfig)loaded.Duplicate(true);
        }
        return CreateDefault();
    }

    public static WhirlpoolConfig CreateDefault()
    {
        var d = WhirlpoolSettings.Default;
        return new WhirlpoolConfig
        {
            Enabled = d.Enabled,
            MaxActiveSlots = d.MaxActiveSlots,
            MaxMajorActive = d.MaxMajorActive,
            SpawnCheckIntervalSeconds = d.SpawnCheckIntervalSeconds,
            BaseSpawnChance = d.BaseSpawnChance,
            StormSpawnChance = d.StormSpawnChance,
            ClusterChance = d.ClusterChance,
            MinSpawnDistanceMeters = d.MinSpawnDistanceMeters,
            MaxSpawnDistanceMeters = d.MaxSpawnDistanceMeters,
            PlayerStandoffMeters = d.PlayerStandoffMeters,
            DespawnDistanceMeters = d.DespawnDistanceMeters,
            ShorelineClearanceMeters = d.ShorelineClearanceMeters,
            BerthClearanceMeters = d.BerthClearanceMeters,
            ObstacleClearanceMeters = d.ObstacleClearanceMeters,
            PairSeparationMeters = d.PairSeparationMeters,
            DriftSpeedMetersPerSecond = d.DriftSpeedMetersPerSecond,
            StrengthMultiplier = d.StrengthMultiplier,
            DepthMultiplier = d.DepthMultiplier,
            FlowMultiplier = d.FlowMultiplier,
            FoamMultiplier = d.FoamMultiplier,
            MistIntensityMultiplier = d.MistIntensityMultiplier,
            Small = WhirlpoolTierConfig.FromSpec(d.Small),
            Medium = WhirlpoolTierConfig.FromSpec(d.Medium),
            Large = WhirlpoolTierConfig.FromSpec(d.Large),
            ExtraLarge = WhirlpoolTierConfig.FromSpec(d.ExtraLarge),
        };
    }
}
