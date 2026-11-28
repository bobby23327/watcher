using Godot;
using System;
using static LighthouseBeacon;

internal sealed class LighthouseSignal
{
    private const float NightContrastSunHeight = -0.16f;
    private const float DayContrastSunHeight = 0.25f;
    private const float DaylightRadianceFraction = 0.12f;

    internal bool Powered { get; set; } = true;
    internal OpticalFilter Filter { get; set; } = OpticalFilter.Amber;
    internal BeamQuality Quality { get; set; } = BeamQuality.High;
    internal LensFaces Faces { get; set; } = LensFaces.Single;
    internal float RotationsPerMinute { get; set; } = 2.2f;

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
        if (!Powered || Quality == BeamQuality.Off) return default;
        var origin = projector.Origin;
        var axis = -projector.Basis.Z.Normalized();
        var tint = FilterColors[(int)Filter].SrgbToLinear();
        float gain = Mathf.Lerp(1f, DaylightRadianceFraction, daylight) * transmission;
        return new(new(origin.X, origin.Y, origin.Z, (int)Faces), new(axis.X, axis.Y, axis.Z, weather),
            new(tint.R * gain, tint.G * gain, tint.B * gain, (int)Quality), seaLevel, lanternCenter, lanternRadius);
    }
}
