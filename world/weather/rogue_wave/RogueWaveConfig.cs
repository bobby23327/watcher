using Godot;
using System;
using Watcher.Domain.Voyage;

[Tool, GlobalClass]
public partial class RogueWaveConfig : Resource
{
    public const string DefaultResourcePath = "res://world/weather/rogue_wave/voyage_rogue_waves.tres";

    [ExportGroup("Spawning and limits")]
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "1,2,1")] public int MaxActiveSlots { get; set; } = 2;
    [Export(PropertyHint.Range, "2,300,1,suffix:s")] public float MinSpawnIntervalSeconds { get; set; } = 22f;
    [Export(PropertyHint.Range, "2,300,1,suffix:s")] public float MaxSpawnIntervalSeconds { get; set; } = 44f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float BaseSpawnChance { get; set; } = 0.45f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float StormSpawnChance { get; set; } = 0.88f;
    [Export(PropertyHint.Range, "50,500,5,suffix:m")] public float MinSpawnDistanceMeters { get; set; } = 145f;
    [Export(PropertyHint.Range, "80,600,5,suffix:m")] public float MaxSpawnDistanceMeters { get; set; } = 235f;
    [Export(PropertyHint.Range, "0,90,1,suffix:deg")] public float CrossAngleMinDegrees { get; set; } = 35f;
    [Export(PropertyHint.Range, "0,135,1,suffix:deg")] public float CrossAngleMaxDegrees { get; set; } = 88f;
    [Export(PropertyHint.Range, "200,1400,20,suffix:m")] public float DespawnDistanceMeters { get; set; } = 620f;

    [ExportGroup("Clearances")]
    [Export(PropertyHint.Range, "6,180,2,suffix:m")] public float ShorelineClearanceMeters { get; set; } = 38f;
    [Export(PropertyHint.Range, "20,250,5,suffix:m")] public float BerthClearanceMeters { get; set; } = 95f;
    [Export(PropertyHint.Range, "4,160,2,suffix:m")] public float ObstacleClearanceMeters { get; set; } = 28f;

    [ExportGroup("Global tuning multipliers")]
    [Export(PropertyHint.Range, "0,2,0.05")] public float HeightMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2.5,0.05")] public float FoamMultiplier { get; set; } = 1.15f;
    [Export(PropertyHint.Range, "0,2.5,0.05")] public float SprayMultiplier { get; set; } = 1.25f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float ChopMultiplier { get; set; } = 1.10f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float CrestGlowIntensity { get; set; } = 0.90f;

    [ExportGroup("Tiers")]
    [Export] public RogueWaveTierConfig CrossSwell { get; set; }
    [Export] public RogueWaveTierConfig FreakWave { get; set; }
    [Export] public RogueWaveTierConfig MonsterWall { get; set; }

    public Vector4 OpticalParameters() => new(FoamMultiplier, CrestGlowIntensity, ChopMultiplier, 1f);

    public RogueWaveSettings ToSettings()
    {
        var d = RogueWaveSettings.Default;
        var settings = new RogueWaveSettings(
            Enabled,
            MaxActiveSlots,
            new(MinSpawnIntervalSeconds, MaxSpawnIntervalSeconds),
            BaseSpawnChance,
            StormSpawnChance,
            MinSpawnDistanceMeters,
            MaxSpawnDistanceMeters,
            CrossAngleMinDegrees,
            CrossAngleMaxDegrees,
            DespawnDistanceMeters,
            ShorelineClearanceMeters,
            BerthClearanceMeters,
            ObstacleClearanceMeters,
            HeightMultiplier,
            FoamMultiplier,
            SprayMultiplier,
            ChopMultiplier,
            CrossSwell != null ? CrossSwell.ToSpec() : d.CrossSwell,
            FreakWave != null ? FreakWave.ToSpec() : d.FreakWave,
            MonsterWall != null ? MonsterWall.ToSpec() : d.MonsterWall);
        settings.Validate();
        if (!float.IsFinite(CrestGlowIntensity) || CrestGlowIntensity is < 0f or > 2f)
            throw new ArgumentOutOfRangeException(nameof(CrestGlowIntensity));
        return settings;
    }

    public static RogueWaveConfig LoadDefault()
    {
        if (ResourceLoader.Exists(DefaultResourcePath))
        {
            var loaded = ResourceLoader.Load<RogueWaveConfig>(DefaultResourcePath);
            if (loaded != null) return (RogueWaveConfig)loaded.Duplicate(true);
        }
        return CreateDefault();
    }

    public static RogueWaveConfig CreateDefault()
    {
        var d = RogueWaveSettings.Default;
        return new RogueWaveConfig
        {
            Enabled = d.Enabled,
            MaxActiveSlots = d.MaxActiveSlots,
            MinSpawnIntervalSeconds = d.SpawnIntervalSeconds.Min,
            MaxSpawnIntervalSeconds = d.SpawnIntervalSeconds.Max,
            BaseSpawnChance = d.BaseSpawnChance,
            StormSpawnChance = d.StormSpawnChance,
            MinSpawnDistanceMeters = d.MinSpawnDistanceMeters,
            MaxSpawnDistanceMeters = d.MaxSpawnDistanceMeters,
            CrossAngleMinDegrees = d.CrossAngleMinDegrees,
            CrossAngleMaxDegrees = d.CrossAngleMaxDegrees,
            DespawnDistanceMeters = d.DespawnDistanceMeters,
            ShorelineClearanceMeters = d.ShorelineClearanceMeters,
            BerthClearanceMeters = d.BerthClearanceMeters,
            ObstacleClearanceMeters = d.ObstacleClearanceMeters,
            HeightMultiplier = d.HeightMultiplier,
            FoamMultiplier = 1.15f,
            SprayMultiplier = 1.25f,
            ChopMultiplier = 1.10f,
            CrestGlowIntensity = 0.90f,
            CrossSwell = RogueWaveTierConfig.FromSpec(d.CrossSwell),
            FreakWave = RogueWaveTierConfig.FromSpec(d.FreakWave),
            MonsterWall = RogueWaveTierConfig.FromSpec(d.MonsterWall),
        };
    }
}
