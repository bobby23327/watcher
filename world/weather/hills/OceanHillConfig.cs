using Godot;
using System;

public enum OceanHillView { Full, MacroOnly, WavesOnly, ElevationHeatmap, SlopeHeatmap, Contours }

[Tool, GlobalClass]
public partial class OceanHillConfig : Resource
{
    public const int MinHills = 8, MaxHills = 64;
    public const float MinimumSlopeLimitDegrees = 18f, MaximumSupportedSlopeDegrees = 24f;

    [ExportGroup("Offshore hill trains")]
    [Export] public int Seed { get; set; } = 62417;
    [Export(PropertyHint.Range, "8,64,1")] public int HillCount { get; set; } = 48;
    [Export(PropertyHint.Range, "0,2,0.01")] public float HeightScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.65,2,0.01")] public float RadiusScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float Heterogeneity { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01")] public float ValleyDepthScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.65,1.5,0.01")] public float SharpnessScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,20,0.1,suffix:m")] public float DomainWarpStrength { get; set; } = 10f;
    [Export(PropertyHint.Range, "0,3,0.01")] public float DriftSpeedScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.25,1,0.01")] public float BreathSpeedScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "18,24,0.1,suffix:°")] public float MaximumSlopeLimitDegrees { get; set; } = MaximumSupportedSlopeDegrees;
    internal float MaximumSlope => Mathf.Tan(Mathf.DegToRad(MaximumSlopeLimitDegrees));

    [ExportGroup("Surface wave coupling")]
    [Export(PropertyHint.Range, "0,2,0.01")] public float WaveAmpScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01")] public float WaveSteepness { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.5,2,0.01")] public float WaveFreqScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float CrestCouplingStrength { get; set; } = 0.32f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float NormalProjectionMix { get; set; } = 0.28f;
    [Export(PropertyHint.Range, "0.5,2,0.01")] public float FoamThreshold { get; set; } = 1f;

    [ExportGroup("Shading and coastal boundary")]
    [Export(PropertyHint.Range, "0,2,0.01")] public float SssIntensity { get; set; } = 0.85f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float StylizedBanding { get; set; } = 0.24f;
    [Export(PropertyHint.Range, "60,320,1,suffix:m")] public float CoastalFadeRadius { get; set; } = 160f;
    [Export] public OceanHillView ViewMode { get; set; }
    [Export(PropertyHint.Range, "0.25,5,0.05,suffix:m")] public float ContourInterval { get; set; } = 1f;

    public void Validate()
    {
        if (HillCount is < MinHills or > MaxHills) throw new ArgumentOutOfRangeException(nameof(HillCount));
        if (!Enum.IsDefined(ViewMode)) throw new ArgumentOutOfRangeException(nameof(ViewMode));
        Range(HeightScale, 0, 2, nameof(HeightScale));
        Range(RadiusScale, 0.65f, 2, nameof(RadiusScale));
        Range(Heterogeneity, 0, 1, nameof(Heterogeneity));
        Range(ValleyDepthScale, 0, 2, nameof(ValleyDepthScale));
        Range(SharpnessScale, 0.65f, 1.5f, nameof(SharpnessScale));
        Range(DomainWarpStrength, 0, 20, nameof(DomainWarpStrength));
        Range(DriftSpeedScale, 0, 3, nameof(DriftSpeedScale));
        Range(BreathSpeedScale, 0.25f, 1, nameof(BreathSpeedScale));
        Range(MaximumSlopeLimitDegrees, MinimumSlopeLimitDegrees, MaximumSupportedSlopeDegrees, nameof(MaximumSlopeLimitDegrees));
        Range(WaveAmpScale, 0, 2, nameof(WaveAmpScale));
        Range(WaveSteepness, 0, 2, nameof(WaveSteepness));
        Range(WaveFreqScale, 0.5f, 2, nameof(WaveFreqScale));
        Range(CrestCouplingStrength, 0, 1, nameof(CrestCouplingStrength));
        Range(NormalProjectionMix, 0, 0.5f, nameof(NormalProjectionMix));
        Range(FoamThreshold, 0.5f, 2, nameof(FoamThreshold));
        Range(SssIntensity, 0, 2, nameof(SssIntensity));
        Range(StylizedBanding, 0, 1, nameof(StylizedBanding));
        Range(CoastalFadeRadius, 60, 320, nameof(CoastalFadeRadius));
        Range(ContourInterval, 0.25f, 5, nameof(ContourInterval));
    }

    private static void Range(float value, float min, float max, string name)
    {
        if (!float.IsFinite(value) || value < min || value > max) throw new ArgumentOutOfRangeException(name);
    }
}
