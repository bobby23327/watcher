using System;
using System.Text.Json.Serialization;

// Copies of edited profiles travel with the voyage so a different inspector or HUD session restores the same sea.
public sealed record VoyageHillSettings(
    [property: JsonRequired] int Seed,
    [property: JsonRequired] int HillCount,
    [property: JsonRequired] float HeightScale,
    [property: JsonRequired] float RadiusScale,
    [property: JsonRequired] float Heterogeneity,
    [property: JsonRequired] float ValleyDepthScale,
    [property: JsonRequired] float SharpnessScale,
    [property: JsonRequired] float DomainWarpStrength,
    [property: JsonRequired] float DriftSpeedScale,
    [property: JsonRequired] float BreathSpeedScale,
    [property: JsonRequired] float NormalSlopeLimitDegrees,
    [property: JsonRequired] float StormSlopeLimitDegrees,
    [property: JsonRequired] float WaveAmpScale,
    [property: JsonRequired] float WaveSteepness,
    [property: JsonRequired] float WaveFreqScale,
    [property: JsonRequired] float CrestCouplingStrength,
    [property: JsonRequired] float NormalProjectionMix,
    [property: JsonRequired] float FoamThreshold,
    [property: JsonRequired] float SssIntensity,
    [property: JsonRequired] float StylizedBanding,
    [property: JsonRequired] float CoastalFadeRadius,
    [property: JsonRequired] OceanHillView ViewMode,
    [property: JsonRequired] float ContourInterval,
    [property: JsonRequired] double DriftPhase,
    [property: JsonRequired] double BreathPhase)
{
    private const float MinimumLegacyNormalSlopeLimitDegrees = 6f;
    private const float DefaultLegacyNormalSlopeLimitDegrees = 18f;

    internal OceanHillPhase Phase => new(DriftPhase, BreathPhase);

    internal static VoyageHillSettings From(OceanHillConfig profile, OceanHillPhase phase) =>
        new(profile.Seed, profile.HillCount, profile.HeightScale, profile.RadiusScale, profile.Heterogeneity,
            profile.ValleyDepthScale, profile.SharpnessScale, profile.DomainWarpStrength, profile.DriftSpeedScale,
            profile.BreathSpeedScale, DefaultLegacyNormalSlopeLimitDegrees, profile.MaximumSlopeLimitDegrees,
            profile.WaveAmpScale, profile.WaveSteepness, profile.WaveFreqScale, profile.CrestCouplingStrength,
            profile.NormalProjectionMix, profile.FoamThreshold, profile.SssIntensity, profile.StylizedBanding,
            profile.CoastalFadeRadius, profile.ViewMode, profile.ContourInterval, phase.Drift, phase.Breath);

    internal OceanHillConfig ToConfig() => new()
    {
        Seed = Seed, HillCount = HillCount, HeightScale = HeightScale, RadiusScale = RadiusScale,
        Heterogeneity = Heterogeneity, ValleyDepthScale = ValleyDepthScale, SharpnessScale = SharpnessScale,
        DomainWarpStrength = DomainWarpStrength, DriftSpeedScale = DriftSpeedScale, BreathSpeedScale = BreathSpeedScale,
        MaximumSlopeLimitDegrees = StormSlopeLimitDegrees,
        WaveAmpScale = WaveAmpScale, WaveSteepness = WaveSteepness, WaveFreqScale = WaveFreqScale,
        CrestCouplingStrength = CrestCouplingStrength, NormalProjectionMix = NormalProjectionMix,
        FoamThreshold = FoamThreshold, SssIntensity = SssIntensity, StylizedBanding = StylizedBanding,
        CoastalFadeRadius = CoastalFadeRadius, ViewMode = ViewMode, ContourInterval = ContourInterval
    };

    internal void Validate()
    {
        if (!float.IsFinite(NormalSlopeLimitDegrees) ||
            NormalSlopeLimitDegrees is < MinimumLegacyNormalSlopeLimitDegrees or > DefaultLegacyNormalSlopeLimitDegrees)
            throw new ArgumentOutOfRangeException(nameof(NormalSlopeLimitDegrees));
        using var config = ToConfig();
        config.Validate();
        Phase.Validate();
    }
}
