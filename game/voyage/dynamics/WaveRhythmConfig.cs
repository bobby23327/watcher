using Godot;
using Watcher.Domain.Voyage;

[Tool, GlobalClass]
public partial class WaveRhythmConfig : Resource
{
    public const string DefaultResourcePath = "res://game/voyage/dynamics/wave_rhythm.tres";

    [Export] public bool Enabled { get; set; } = true;

    [ExportGroup("Head-sea & quartering cut")]
    [Export(PropertyHint.Range, "0.01,0.5,0.005")] public float HeadClimbSlopeThreshold { get; set; } = 0.085f;
    [Export(PropertyHint.Range, "0.08,1.0,0.01")] public float HeadClimbFullSlope { get; set; } = 0.30f;
    [Export(PropertyHint.Range, "0.35,0.95,0.01")] public float HeadOnAlignmentStart { get; set; } = 0.74f;
    [Export(PropertyHint.Range, "0.50,1.0,0.01")] public float HeadOnAlignmentFull { get; set; } = 0.96f;
    [Export(PropertyHint.Range, "0.0,1.0,0.02")] public float HeadOnThrottleThreshold { get; set; } = 0.56f;
    [Export(PropertyHint.Range, "0.0,8.0,0.05")] public float HeadSlamDragMetersPerSecondSquared { get; set; } = 2.35f;
    [Export(PropertyHint.Range, "0.1,0.8,0.01")] public float ObliqueCutMinAlignment { get; set; } = 0.34f;
    [Export(PropertyHint.Range, "0.2,0.9,0.01")] public float ObliqueCutPeakAlignment { get; set; } = 0.66f;
    [Export(PropertyHint.Range, "0.4,1.0,0.01")] public float ObliqueCutMaxAlignment { get; set; } = 0.92f;
    [Export(PropertyHint.Range, "0.0,0.95,0.02")] public float ObliqueDragReliefFraction { get; set; } = 0.62f;
    [Export(PropertyHint.Range, "0.0,1.0,0.02")] public float ObliqueStabilityAssist { get; set; } = 0.30f;

    [ExportGroup("Down-wave surfing boost")]
    [Export(PropertyHint.Range, "0.01,0.5,0.005")] public float SurfSlopeThreshold { get; set; } = 0.060f;
    [Export(PropertyHint.Range, "0.08,1.0,0.01")] public float SurfFullSlope { get; set; } = 0.26f;
    [Export(PropertyHint.Range, "0.5,10.0,0.2,suffix:m/s")] public float SurfMinSpeedMetersPerSecond { get; set; } = 3.4f;
    [Export(PropertyHint.Range, "0.0,1.0,0.02")] public float SurfMinThrottle { get; set; } = 0.28f;
    [Export(PropertyHint.Range, "0.0,5.0,0.05")] public float SurfAccelerationMetersPerSecondSquared { get; set; } = 1.55f;
    [Export(PropertyHint.Range, "0.0,0.6,0.02")] public float SurfDragReductionFraction { get; set; } = 0.28f;
    [Export(PropertyHint.Range, "12.0,22.0,0.2,suffix:m/s")] public float MaxSurfSpeedMetersPerSecond { get; set; } = 16.2f;
    [Export(PropertyHint.Range, "0.2,10.0,0.05")] public float SurfChargeRatePerSecond { get; set; } = 2.25f;
    [Export(PropertyHint.Range, "0.1,5.0,0.05")] public float SurfDecayRatePerSecond { get; set; } = 0.58f;
    [Export(PropertyHint.Range, "0.0,1.5,0.05")] public float RogueBackSurfBonus { get; set; } = 0.55f;

    [ExportGroup("Beam-sea broaching & camera")]
    [Export(PropertyHint.Range, "0.02,0.6,0.01")] public float BeamSlopeThreshold { get; set; } = 0.11f;
    [Export(PropertyHint.Range, "0.10,1.0,0.01")] public float BeamFullSlope { get; set; } = 0.34f;
    [Export(PropertyHint.Range, "0.0,5.0,0.05")] public float BeamRollTorqueScale { get; set; } = 1.85f;
    [Export(PropertyHint.Range, "0.0,4.0,0.05")] public float BeamYawTorqueScale { get; set; } = 0.78f;
    [Export(PropertyHint.Range, "12.0,42.0,1.0,suffix:deg")] public float MaxSafeRollDegrees { get; set; } = 30f;
    [Export(PropertyHint.Range, "0.0,8.0,0.2,suffix:deg")] public float MaxSurfFovDegrees { get; set; } = 3.6f;

    public WaveRhythmSettings ToSettings()
    {
        var s = new WaveRhythmSettings(
            Enabled,
            HeadClimbSlopeThreshold,
            HeadClimbFullSlope,
            HeadOnAlignmentStart,
            HeadOnAlignmentFull,
            HeadOnThrottleThreshold,
            HeadSlamDragMetersPerSecondSquared,
            ObliqueCutMinAlignment,
            ObliqueCutPeakAlignment,
            ObliqueCutMaxAlignment,
            ObliqueDragReliefFraction,
            ObliqueStabilityAssist,
            SurfSlopeThreshold,
            SurfFullSlope,
            SurfMinSpeedMetersPerSecond,
            SurfMinThrottle,
            SurfAccelerationMetersPerSecondSquared,
            SurfDragReductionFraction,
            MaxSurfSpeedMetersPerSecond,
            SurfChargeRatePerSecond,
            SurfDecayRatePerSecond,
            RogueBackSurfBonus,
            BeamSlopeThreshold,
            BeamFullSlope,
            BeamRollTorqueScale,
            BeamYawTorqueScale,
            MaxSafeRollDegrees,
            MaxSurfFovDegrees);
        s.Validate();
        return s;
    }

    public static WaveRhythmConfig LoadDefault()
    {
        if (ResourceLoader.Exists(DefaultResourcePath))
        {
            var loaded = ResourceLoader.Load<WaveRhythmConfig>(DefaultResourcePath);
            if (loaded != null) return (WaveRhythmConfig)loaded.Duplicate(true);
        }
        return new WaveRhythmConfig();
    }
}
