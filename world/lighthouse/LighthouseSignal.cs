using Godot;
using System;
using static LighthouseBeacon;

internal sealed class LighthouseSignal
{
    private const float NightContrastSunHeight = -0.16f;
    private const float DayContrastSunHeight = 0.25f;
    private const float DaylightRadianceFraction = 0.12f;
    private const float WarmMidpoint = 0.48f;
    private static readonly Color DeepEmberColor = new("#ff3e10");
    private static readonly Color WarmOrangeColor = new("#ffaa3a");

    internal bool Powered { get; set; } = true;
    internal OpticalFilter Filter { get; set; } = OpticalFilter.Amber;
    internal BeamQuality Quality { get; set; } = BeamQuality.High;
    internal LensFaces Faces { get; set; } = LensFaces.Single;
    internal float RotationsPerMinute { get; set; } = 2.2f;
    internal float FilamentGain { get; private set; } = 1f;
    internal float ChamberGain { get; private set; } = 1f;
    internal float BeamGain { get; private set; } = 1f;
    internal float ColorWarmth { get; private set; } = 1f;
    internal float RotorSpeedFraction { get; private set; } = 1f;

    internal void SetWarmupEnvelope(float filamentGain, float chamberGain, float beamGain,
        float colorWarmth, float rotorSpeedFraction)
    {
        FilamentGain = Mathf.Max(0f, filamentGain);
        ChamberGain = Mathf.Max(0f, chamberGain);
        BeamGain = Mathf.Max(0f, beamGain);
        ColorWarmth = Mathf.Clamp(colorWarmth, 0f, 1f);
        RotorSpeedFraction = Mathf.Clamp(rotorSpeedFraction, 0f, 1f);
    }

    internal void ResetWarmupEnvelope() => SetWarmupEnvelope(1f, 1f, 1f, 1f, 1f);

    internal Color EffectiveFilterColor()
    {
        var target = FilterColors[(int)Filter];
        if (ColorWarmth >= 0.999f) return target;
        if (ColorWarmth <= WarmMidpoint)
            return DeepEmberColor.Lerp(WarmOrangeColor, ColorWarmth / WarmMidpoint);
        return WarmOrangeColor.Lerp(target, (ColorWarmth - WarmMidpoint) / (1f - WarmMidpoint));
    }

    internal float RotationAt(double playbackSeconds) => (float)(Math.Tau * (playbackSeconds * RotationsPerMinute / 60d % 1d));

    internal static float ExteriorDaylight(float altitude, float skyTransmission)
    {
        if (!float.IsFinite(altitude) || altitude is < -1f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(altitude));
        if (!float.IsFinite(skyTransmission) || skyTransmission is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(skyTransmission));
        return skyTransmission * Mathf.SmoothStep(NightContrastSunHeight, DayContrastSunHeight, altitude);
    }

    internal OffshoreBeam Capture(Transform3D projector, Vector3 lanternCenter, float lanternRadius,
        float seaLevel, float daylight, float weather, float transmission)
    {
        if (!Enum.IsDefined(Quality) || !Enum.IsDefined(Faces))
            throw new InvalidOperationException("Unsupported offshore lighthouse optics.");
        if (!Powered || Quality == BeamQuality.Off || BeamGain <= 0.0001f) return default;
        var origin = projector.Origin;
        var axis = -projector.Basis.Z.Normalized();
        var tint = EffectiveFilterColor().SrgbToLinear();
        float gain = Mathf.Lerp(1f, DaylightRadianceFraction, daylight) * transmission * BeamGain;
        return new(new(origin.X, origin.Y, origin.Z, (int)Faces), new(axis.X, axis.Y, axis.Z, weather),
            new(tint.R * gain, tint.G * gain, tint.B * gain, (int)Quality), seaLevel, lanternCenter, lanternRadius);
    }
}
