using Godot;
using System;

public enum AuroraMode
{
    Automatic = 0,
    Manual = 1,
}

public readonly record struct AuroraSnapshot(
    AuroraMode Mode,
    float BaseIntensity,
    float EffectiveIntensity,
    float Substorm,
    float ClockSeconds,
    float OvalShift,
    Vector3 AmbientColor)
{
    public bool IsVisible => EffectiveIntensity > AuroraState.VisibilityThreshold;
    public Vector4 ShaderParams => new(EffectiveIntensity, Substorm, ClockSeconds, OvalShift);
}

/// <summary>
/// Deterministic 61°N North Sea geomagnetic aurora driver.
/// Clear nights maintain a soft northern auroral arc; periodic geomagnetic substorms
/// expand bright multi-curtain ribbons overhead and raise ocean/cloud ambient tinting.
/// </summary>
public sealed class AuroraState
{
    internal const float VisibilityThreshold = 0.001f;
    public const float MaxIntensity = 1.5f;
    private const float QuietArcIntensity = 0.46f;
    private const float QuietArcModulation = 0.12f;
    private const float QuietSubstormLevel = 0.22f;
    private const float SubstormPeakIntensity = 0.92f;
    private const float SubstormPeakLevel = 0.94f;
    // Roughly one geomagnetic surge every 2.2 island days (~44 env minutes), lasting ~210 env seconds.
    private const double SubstormCycleSeconds = 2640.0;
    private const double SubstormWindowSeconds = 210.0;
    private const float TwilightFadeStartSolarY = -0.02f;
    private const float FullNightSolarY = -0.17f;
    private static readonly Vector3 QuietAmbientLinear = new(0.014f, 0.084f, 0.080f);
    private static readonly Vector3 SubstormAmbientLinear = new(0.048f, 0.208f, 0.194f);

    private double _clockSeconds;
    private float _manualIntensity;
    private float _manualSubstorm;

    public AuroraMode Mode { get; private set; } = AuroraMode.Automatic;
    public float ManualIntensity => _manualIntensity;
    public float ManualSubstorm => _manualSubstorm;

    public void Advance(double environmentSeconds)
    {
        if (!double.IsFinite(environmentSeconds) || environmentSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(environmentSeconds));
        // Ribbon noise scrolls through non-periodic coordinates. Retain its accumulated time across epochs.
        _clockSeconds += environmentSeconds;
    }

    public void SetManual(float intensity, float substorm)
    {
        if (!float.IsFinite(intensity) || intensity < 0f || intensity > MaxIntensity)
            throw new ArgumentOutOfRangeException(nameof(intensity));
        if (!float.IsFinite(substorm) || substorm < 0f || substorm > 1f)
            throw new ArgumentOutOfRangeException(nameof(substorm));
        Mode = AuroraMode.Manual;
        _manualIntensity = intensity;
        _manualSubstorm = substorm;
    }

    public void SetAutomatic() => Mode = AuroraMode.Automatic;

    public AuroraSnapshot Evaluate(int seed, double playbackSeconds, float solarAltitude, float squallWeight, float cloudWallCover)
    {
        if (!double.IsFinite(playbackSeconds) || playbackSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
        if (!float.IsFinite(solarAltitude)) throw new ArgumentOutOfRangeException(nameof(solarAltitude));
        if (!float.IsFinite(squallWeight) || squallWeight < 0f || squallWeight > 1f)
            throw new ArgumentOutOfRangeException(nameof(squallWeight));
        if (!float.IsFinite(cloudWallCover) || cloudWallCover < 0f || cloudWallCover > 1f)
            throw new ArgumentOutOfRangeException(nameof(cloudWallCover));

        float nightGate = 1f - Mathf.SmoothStep(FullNightSolarY, TwilightFadeStartSolarY, solarAltitude);
        float baseIntensity, substorm, ovalShift;
        if (Mode == AuroraMode.Manual)
        {
            baseIntensity = _manualIntensity;
            substorm = _manualSubstorm;
            ovalShift = Mathf.Lerp(-0.15f, 0.35f, substorm);
        }
        else
        {
            EvaluateGeomagneticCycle(seed, playbackSeconds, out baseIntensity, out substorm, out ovalShift);
        }

        // Storm decks still physically occlude aurora in PostSky; only gently damp ambient spill under thick storm cover.
        float effective = baseIntensity * nightGate;
        float skyOpenness = (1f - 0.55f * squallWeight) * (1f - 0.85f * cloudWallCover);
        Vector3 ambient = effective <= VisibilityThreshold
            ? Vector3.Zero
            : QuietAmbientLinear.Lerp(SubstormAmbientLinear, substorm) * (effective * skyOpenness);
        return new(Mode, baseIntensity, effective, substorm, (float)_clockSeconds, ovalShift, ambient);
    }

    private static void EvaluateGeomagneticCycle(int seed, double playbackSeconds,
        out float intensity, out float substorm, out float ovalShift)
    {
        uint seedBits = unchecked((uint)seed);
        uint hash = HashSeed(seedBits);
        double phaseOffset = (hash & 0xFFFFu) / 65536.0 * SubstormCycleSeconds;
        double cycleTime = playbackSeconds + phaseOffset;
        double cycleIndex = Math.Floor(cycleTime / SubstormCycleSeconds);
        double withinCycle = cycleTime - cycleIndex * SubstormCycleSeconds;

        // Per-cycle deterministic jitter keeps substorm timing natural across sessions and saves.
        uint cycleBits = unchecked((uint)(cycleIndex % (1L << 32)) * 2654435761u);
        uint cycleHash = HashSeed(seedBits ^ cycleBits);
        double windowStart = 0.18 * SubstormCycleSeconds
            + ((cycleHash & 0xFFFFu) / 65536.0) * (0.64 * SubstormCycleSeconds);
        double distance = Math.Abs(withinCycle - windowStart);
        float surge = distance < SubstormWindowSeconds
            ? 0.5f + 0.5f * Mathf.Cos((float)(Math.PI * distance / SubstormWindowSeconds))
            : 0f;
        surge *= surge;

        float slowBreath = 0.5f + 0.5f * (float)Math.Sin(cycleTime * 0.017 + (hash >> 16) * 0.001);
        float quiet = QuietArcIntensity + QuietArcModulation * (slowBreath - 0.5f);
        intensity = Mathf.Lerp(quiet, SubstormPeakIntensity, surge);
        substorm = Mathf.Lerp(QuietSubstormLevel, SubstormPeakLevel, surge);
        ovalShift = Mathf.Lerp(-0.20f, 0.35f, surge) + 0.12f * (float)Math.Sin(cycleTime * 0.009);
    }

    private static uint HashSeed(uint x)
    {
        x ^= x >> 16;
        x = unchecked(x * 0x7FEB352Du);
        x ^= x >> 15;
        x = unchecked(x * 0x846CA68Bu);
        x ^= x >> 16;
        return x;
    }
}
