using System;

namespace Watcher.Domain.Stations;

public enum TowerLightTier
{
    HarbourDiesel = 0,
    PorchAndBase = 1,
    WatchFloor = 2,
    LanternDeck = 3,
}

public readonly record struct TowerWakeSample(
    float ElapsedSeconds,
    float DieselAudioGain,
    float DieselPitchScale,
    float DieselExhaustScale,
    float HarbourDieselLight,
    float PorchAndBaseLight,
    float WatchFloorLight,
    float LanternDeckLight,
    float BeaconFilamentGain,
    float BeaconChamberGain,
    float BeaconBeamGain,
    float BeaconColorWarmth,
    float BeaconRotorSpeedFraction)
{
    public static TowerWakeSample Steady { get; } = new(
        TowerWakeSequence.TotalDurationSeconds,
        1f, 1f, 1f,
        1f, 1f, 1f, 1f,
        1f, 1f, 1f, 1f, 1f);

    public float LightGain(TowerLightTier tier) => tier switch
    {
        TowerLightTier.HarbourDiesel => HarbourDieselLight,
        TowerLightTier.PorchAndBase => PorchAndBaseLight,
        TowerLightTier.WatchFloor => WatchFloorLight,
        TowerLightTier.LanternDeck => LanternDeckLight,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };
}

public static class TowerWakeSequence
{
    public const float TotalDurationSeconds = 5.20f;
    public const float PorchBreakerTimeSeconds = 1.45f;
    public const float WatchBreakerTimeSeconds = 2.05f;
    public const float LanternDeckBreakerTimeSeconds = 2.60f;
    public const float ArcStrikeTimeSeconds = 3.18f;
    public const float BeaconLitDialogueDelaySeconds = 3.25f;

    private const float DieselMinPitch = 0.56f;
    private const float DieselPitchRampSeconds = 1.85f;
    private const float DieselAudioRampSeconds = 1.60f;
    private const float BeaconIgnitionStartSeconds = 2.45f;
    private const float BeaconStrikeEndSeconds = 4.25f;
    private const float BeaconPeakOvershoot = 1.38f;
    private const float ChamberPeakOvershoot = 1.72f;
    private const float RotorSpinStartSeconds = 2.80f;
    private const float RotorSpinFullSeconds = 5.10f;

    public static TowerWakeSample Evaluate(float elapsedSeconds)
    {
        if (!float.IsFinite(elapsedSeconds) || elapsedSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        if (elapsedSeconds >= TotalDurationSeconds) return TowerWakeSample.Steady;

        float dieselGain = SmoothStep(0.05f, DieselAudioRampSeconds, elapsedSeconds);
        float dieselPitch = Lerp(DieselMinPitch, 1f, SmoothStep(0.18f, DieselPitchRampSeconds, elapsedSeconds));
        float exhaustBurst = Pulse(elapsedSeconds, 0.20f, 0.72f, 1.80f);
        float exhaustScale = Math.Clamp(0.25f + 0.75f * dieselGain + 0.85f * exhaustBurst, 0.25f, 1.90f);

        float dieselLight = EvaluateDieselDoorLamp(elapsedSeconds);
        float porchLight = EvaluateTierLamp(elapsedSeconds, PorchBreakerTimeSeconds);
        float watchLight = EvaluateTierLamp(elapsedSeconds, WatchBreakerTimeSeconds);
        float lanternLight = EvaluateTierLamp(elapsedSeconds, LanternDeckBreakerTimeSeconds);

        float filament = EvaluateBeaconFilament(elapsedSeconds);
        float chamber = EvaluateBeaconChamber(elapsedSeconds);
        float beam = EvaluateBeaconBeam(elapsedSeconds);
        float warmth = SmoothStep(BeaconIgnitionStartSeconds, 4.45f, elapsedSeconds);
        float rotorSpeed = SmoothStep(RotorSpinStartSeconds, RotorSpinFullSeconds, elapsedSeconds);

        return new(
            elapsedSeconds,
            dieselGain,
            dieselPitch,
            exhaustScale,
            dieselLight,
            porchLight,
            watchLight,
            lanternLight,
            filament,
            chamber,
            beam,
            warmth,
            rotorSpeed);
    }

    private static float EvaluateDieselDoorLamp(float t)
    {
        if (t < 0.45f) return 0f;
        if (t < 0.72f) return Lerp(0.72f, 0.24f, SmoothStep(0.55f, 0.72f, t)) * SmoothStep(0.45f, 0.54f, t);
        if (t < 1.08f) return Lerp(0.24f, 0.92f, SmoothStep(0.72f, 0.88f, t)) - 0.34f * SmoothStep(0.90f, 1.08f, t);
        return Lerp(0.58f, 1f, SmoothStep(1.08f, 1.42f, t));
    }

    private static float EvaluateTierLamp(float t, float start)
    {
        if (t < start) return 0f;
        float age = t - start;
        if (age >= 0.44f) return 1f;
        float surge = SmoothStep(0f, 0.10f, age) * 0.84f;
        float dip = 0.28f * Pulse(age, 0.11f, 0.19f, 0.27f);
        float settle = SmoothStep(0.22f, 0.44f, age);
        return Math.Clamp(Lerp(surge - dip, 1f, settle), 0f, 1f);
    }

    private static float EvaluateBeaconFilament(float t)
    {
        if (t < BeaconIgnitionStartSeconds) return 0f;
        float preheat = 0.36f * SmoothStep(BeaconIgnitionStartSeconds, ArcStrikeTimeSeconds, t);
        float strike = SmoothStep(ArcStrikeTimeSeconds, BeaconStrikeEndSeconds, t);
        float settle = SmoothStep(BeaconStrikeEndSeconds, TotalDurationSeconds, t);
        float rise = Lerp(preheat, BeaconPeakOvershoot, strike);
        return Lerp(rise, 1f, settle);
    }

    private static float EvaluateBeaconChamber(float t)
    {
        if (t < BeaconIgnitionStartSeconds) return 0f;
        float ember = 0.32f * SmoothStep(BeaconIgnitionStartSeconds, ArcStrikeTimeSeconds, t);
        float strike = SmoothStep(ArcStrikeTimeSeconds, 4.30f, t);
        float settle = SmoothStep(4.30f, TotalDurationSeconds, t);
        return Lerp(Lerp(ember, ChamberPeakOvershoot, strike), 1f, settle);
    }

    private static float EvaluateBeaconBeam(float t)
    {
        if (t < BeaconIgnitionStartSeconds) return 0f;
        float prebeam = 0.08f * SmoothStep(BeaconIgnitionStartSeconds, ArcStrikeTimeSeconds, t);
        float strike = SmoothStep(ArcStrikeTimeSeconds, BeaconStrikeEndSeconds, t);
        float settle = SmoothStep(BeaconStrikeEndSeconds, TotalDurationSeconds, t);
        return Lerp(Lerp(prebeam, BeaconPeakOvershoot, strike), 1f, settle);
    }

    private static float Pulse(float value, float start, float peak, float end)
    {
        if (value <= start || value >= end) return 0f;
        return value <= peak ? SmoothStep(start, peak, value) : 1f - SmoothStep(peak, end, value);
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
