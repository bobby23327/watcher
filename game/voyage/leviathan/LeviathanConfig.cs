using Godot;
using System;

[Tool, GlobalClass]
public partial class LeviathanConfig : Resource
{
    public const string DefaultResourcePath = "res://game/voyage/leviathan/voyage_leviathan.tres";
    private const int BeastLimit = 3;
    private const float LateBreachFloorSeconds = 16f;
    private const float GlobalBreachGapFloorSeconds = 9.5f;

    [ExportGroup("Activation and population")]
    [Export] public bool Enabled { get; set; } = true;
    [Export] public bool RequireLighthouseLit { get; set; } = true;
    [Export] public bool TriggerInauguralBreachOnLight { get; set; } = true;
    [Export(PropertyHint.Range, "1,3,1")] public int MinBeastCount { get; set; } = 1;
    [Export(PropertyHint.Range, "1,3,1")] public int MaxBeastCount { get; set; } = BeastLimit;

    [ExportGroup("Breach pacing")]
    [Export(PropertyHint.Range, "16,180,0.5,or_greater,suffix:s")] public float EarlyBreachIntervalMinSeconds { get; set; } = 48f;
    [Export(PropertyHint.Range, "16,180,0.5,or_greater,suffix:s")] public float EarlyBreachIntervalMaxSeconds { get; set; } = 70f;
    [Export(PropertyHint.Range, "16,120,0.5,or_greater,suffix:s")] public float LateBreachIntervalMinSeconds { get; set; } = LateBreachFloorSeconds;
    [Export(PropertyHint.Range, "16,120,0.5,or_greater,suffix:s")] public float LateBreachIntervalMaxSeconds { get; set; } = 24f;
    [Export(PropertyHint.Range, "9.5,60,0.5,or_greater,suffix:s")] public float MinGlobalBreachGapSeconds { get; set; } = GlobalBreachGapFloorSeconds;
    [Export(PropertyHint.Range, "0.1,30,0.1,or_greater,suffix:min")] public float EscalationMidMinutes { get; set; } = 4f;
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater,suffix:min")] public float EscalationPeakMinutes { get; set; } = 9.5f;

    [ExportGroup("Depth and clearances")]
    [Export(PropertyHint.Range, "1,100,1,or_greater,suffix:m")] public float MinWaterDepthMeters { get; set; } = 14f;
    [Export(PropertyHint.Range, "0,250,1,or_greater,suffix:m")] public float ShorelineClearanceMeters { get; set; } = 68f;
    [Export(PropertyHint.Range, "0,300,1,or_greater,suffix:m")] public float BerthClearanceMeters { get; set; } = 165f;
    [Export(PropertyHint.Range, "0,250,1,or_greater,suffix:m")] public float ObstacleClearanceMeters { get; set; } = 52f;

    [ExportGroup("Encounter distances")]
    [Export(PropertyHint.Range, "1,300,1,or_greater,suffix:m")] public float MinEncounterDistanceMeters { get; set; } = 65f;
    [Export(PropertyHint.Range, "1,600,1,or_greater,suffix:m")] public float MaxEncounterDistanceMeters { get; set; } = 240f;
    [Export(PropertyHint.Range, "1,800,1,or_greater,suffix:m")] public float InauguralSightingDistanceMeters { get; set; } = 310f;
    [Export(PropertyHint.Range, "1,1600,1,or_greater,suffix:m")] public float DespawnDistanceMeters { get; set; } = 780f;

    [ExportGroup("Presentation")]
    [Export(PropertyHint.Range, "0,2.5,0.05,or_greater")] public float WaveHeightMultiplier { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2.5,0.05,or_greater")] public float FoamMultiplier { get; set; } = 1.2f;
    [Export(PropertyHint.Range, "0,2.5,0.05,or_greater")] public float SprayMultiplier { get; set; } = 1.25f;
    [Export(PropertyHint.Range, "0,2.5,0.05,or_greater")] public float CrestGlowIntensity { get; set; } = 0.95f;
    [Export(PropertyHint.Range, "0,2.5,0.05,or_greater")] public float BreachHeightMultiplier { get; set; } = 1f;

    public void Validate()
    {
        if (MinBeastCount is < 1 or > BeastLimit)
            throw new ArgumentOutOfRangeException(nameof(MinBeastCount));
        if (MaxBeastCount < MinBeastCount || MaxBeastCount > BeastLimit)
            throw new ArgumentOutOfRangeException(nameof(MaxBeastCount));
        ValidatePacing();
        ValidatePlacement();
        AtLeast(WaveHeightMultiplier, 0f, nameof(WaveHeightMultiplier));
        AtLeast(FoamMultiplier, 0f, nameof(FoamMultiplier));
        AtLeast(SprayMultiplier, 0f, nameof(SprayMultiplier));
        AtLeast(CrestGlowIntensity, 0f, nameof(CrestGlowIntensity));
        AtLeast(BreachHeightMultiplier, 0f, nameof(BreachHeightMultiplier));
    }

    public Vector4 OpticalParameters() => new(FoamMultiplier, CrestGlowIntensity, SprayMultiplier, 1f);

    public static LeviathanConfig CreateDefault() => new();

    public static LeviathanConfig LoadDefault()
    {
        var resource = ResourceLoader.Load<LeviathanConfig>(DefaultResourcePath)
            ?? throw new InvalidOperationException($"Missing Leviathan configuration '{DefaultResourcePath}'.");
        var config = (LeviathanConfig)resource.Duplicate();
        config.Validate();
        return config;
    }

    private void ValidatePacing()
    {
        AtLeast(LateBreachIntervalMinSeconds, LateBreachFloorSeconds, nameof(LateBreachIntervalMinSeconds));
        AtLeast(LateBreachIntervalMaxSeconds, LateBreachIntervalMinSeconds, nameof(LateBreachIntervalMaxSeconds));
        AtLeast(EarlyBreachIntervalMinSeconds, LateBreachIntervalMinSeconds, nameof(EarlyBreachIntervalMinSeconds));
        AtLeast(EarlyBreachIntervalMaxSeconds, Mathf.Max(EarlyBreachIntervalMinSeconds, LateBreachIntervalMaxSeconds),
            nameof(EarlyBreachIntervalMaxSeconds));
        AtLeast(MinGlobalBreachGapSeconds, GlobalBreachGapFloorSeconds, nameof(MinGlobalBreachGapSeconds));
        Positive(EscalationMidMinutes, nameof(EscalationMidMinutes));
        Positive(EscalationPeakMinutes - EscalationMidMinutes, nameof(EscalationPeakMinutes));
    }

    private void ValidatePlacement()
    {
        Positive(MinWaterDepthMeters, nameof(MinWaterDepthMeters));
        AtLeast(ShorelineClearanceMeters, 0f, nameof(ShorelineClearanceMeters));
        AtLeast(BerthClearanceMeters, 0f, nameof(BerthClearanceMeters));
        AtLeast(ObstacleClearanceMeters, 0f, nameof(ObstacleClearanceMeters));
        Positive(MinEncounterDistanceMeters, nameof(MinEncounterDistanceMeters));
        AtLeast(MaxEncounterDistanceMeters, MinEncounterDistanceMeters, nameof(MaxEncounterDistanceMeters));
        AtLeast(InauguralSightingDistanceMeters, MaxEncounterDistanceMeters, nameof(InauguralSightingDistanceMeters));
        Positive(DespawnDistanceMeters - InauguralSightingDistanceMeters, nameof(DespawnDistanceMeters));
    }

    private static void AtLeast(float value, float minimum, string parameter)
    {
        if (!float.IsFinite(value) || value < minimum)
            throw new ArgumentOutOfRangeException(parameter, value, $"Expected a finite value of at least {minimum}.");
    }

    private static void Positive(float value, string parameter)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(parameter, "Expected a finite positive value or strictly increasing limit.");
    }
}
