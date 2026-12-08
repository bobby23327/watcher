using System;
using System.Numerics;

namespace Watcher.Domain.Voyage;

public readonly record struct LeviathanArcSample(
    float TravelMeters,
    float HeightMeters,
    float VerticalSpeedMps,
    float PitchRadians,
    float RollRadians,
    float SpineArch,
    float FlukePhase,
    float FlukeAmplitude);

public readonly struct LeviathanBreachTrajectory
{
    public float LaunchDepthMeters { get; }
    public float LaunchVerticalSpeedMps { get; }
    public float HorizontalSpeedMps { get; }
    public float GravityMpsSquared { get; }
    public float PeakRollRadians { get; }
    public float EruptionSeconds { get; }
    public float ApexSeconds => LaunchVerticalSpeedMps / GravityMpsSquared;
    public float ApexHeightMeters => HeightAt(ApexSeconds);
    public float SplashdownSeconds { get; }

    public LeviathanBreachTrajectory(float launchDepthMeters, float launchVerticalSpeedMps,
        float horizontalSpeedMps, float gravityMpsSquared, float peakRollRadians)
    {
        RequirePositive(launchDepthMeters, nameof(launchDepthMeters));
        RequirePositive(launchVerticalSpeedMps, nameof(launchVerticalSpeedMps));
        RequirePositive(horizontalSpeedMps, nameof(horizontalSpeedMps));
        RequirePositive(gravityMpsSquared, nameof(gravityMpsSquared));
        LeviathanSettings.Require(float.IsFinite(peakRollRadians), nameof(peakRollRadians));
        float discriminant = launchVerticalSpeedMps * launchVerticalSpeedMps
            - 2f * gravityMpsSquared * launchDepthMeters;
        RequirePositive(discriminant, nameof(launchVerticalSpeedMps));
        float waterlineSpeed = MathF.Sqrt(discriminant);
        LaunchDepthMeters = launchDepthMeters;
        LaunchVerticalSpeedMps = launchVerticalSpeedMps;
        HorizontalSpeedMps = horizontalSpeedMps;
        GravityMpsSquared = gravityMpsSquared;
        PeakRollRadians = peakRollRadians;
        EruptionSeconds = 2f * launchDepthMeters / (launchVerticalSpeedMps + waterlineSpeed);
        SplashdownSeconds = (launchVerticalSpeedMps + waterlineSpeed) / gravityMpsSquared;
        RequirePositive(SplashdownSeconds, nameof(gravityMpsSquared));
    }

    public LeviathanArcSample Sample(float arcSeconds)
    {
        LeviathanSettings.Require(arcSeconds >= 0f && arcSeconds <= SplashdownSeconds, nameof(arcSeconds));
        if (GravityMpsSquared == 0f) throw new InvalidOperationException("The breach trajectory is uninitialized.");
        return SampleArc(arcSeconds);
    }

    internal LeviathanArcSample SampleArc(float seconds)
    {
        float vy = LaunchVerticalSpeedMps - GravityMpsSquared * seconds;
        float pitch = MathF.Atan2(vy, HorizontalSpeedMps);
        float progress = seconds / SplashdownSeconds;
        float roll = PeakRollRadians * LeviathanKinematics.Smooth01(seconds / ApexSeconds);
        float curvature = MathF.Cos(pitch);
        float arch = 0.10f + 0.48f * curvature * curvature * curvature;
        float flukePhase = MathF.Tau * (1.10f * (1f - MathF.Exp(-5f * progress)) + 0.55f * progress * progress);
        float flukeAmplitude = 0.10f + 0.58f * MathF.Pow(1f - progress, 4f) + 0.43f * MathF.Pow(progress, 5f);
        float y = seconds == SplashdownSeconds || seconds == EruptionSeconds ? 0f : HeightAt(seconds);
        return new(seconds * HorizontalSpeedMps, y, vy, pitch, roll, arch, flukePhase, flukeAmplitude);
    }

    private float HeightAt(float seconds) =>
        -LaunchDepthMeters + seconds * (LaunchVerticalSpeedMps - 0.5f * GravityMpsSquared * seconds);

    private static void RequirePositive(float value, string name) =>
        LeviathanSettings.Require(float.IsFinite(value) && value > 0f, name);
}

internal readonly record struct LeviathanPose(
    float Height,
    float Speed,
    float VerticalSpeed,
    float Pitch,
    float Roll,
    float SpineArch,
    float LateralBend,
    float FlukePhase,
    float FlukeAmplitude);

public static class LeviathanKinematics
{
    private const float RecoveryHorizontalDrag = 1.35f;
    private const float ReferenceBodyLengthMeters = 38f;
    private const float ReferenceBodyMassKg = 250_000f;
    internal const float DorsalHeightPerBodyLength = 0.066f;
    internal const float DegreesToRadians = MathF.PI / 180f;

    internal static LeviathanPose PreBreachPose(in LeviathanBreachTrajectory arc, in LeviathanPose start,
        float seconds, float duration)
    {
        var launch = arc.SampleArc(0f);
        float t = seconds / duration;
        float heightGain = launch.HeightMeters - start.Height;
        float ascentPower = duration * launch.VerticalSpeedMps / heightGain;
        float climb = MathF.Pow(t, ascentPower);
        float vy = t > 0f ? launch.VerticalSpeedMps * MathF.Pow(t, ascentPower - 1f) : 0f;
        float lift = Smooth01(t);
        return new(start.Height + heightGain * climb, 0f, vy,
            Lerp(start.Pitch, launch.PitchRadians, lift), Lerp(start.Roll, 0f, lift),
            Lerp(start.SpineArch, launch.SpineArch, lift), Lerp(start.LateralBend, 0f, lift),
            start.FlukePhase + MathF.Tau * t * t * 1.75f, Lerp(start.FlukeAmplitude, launch.FlukeAmplitude, lift));
    }

    internal static LeviathanPose AirPose(in LeviathanBreachTrajectory arc, float seconds, float launchFlukePhase)
    {
        var sample = arc.SampleArc(seconds);
        return new(sample.HeightMeters, arc.HorizontalSpeedMps, sample.VerticalSpeedMps, sample.PitchRadians,
            sample.RollRadians, sample.SpineArch, 0f, launchFlukePhase + sample.FlukePhase, sample.FlukeAmplitude);
    }

    internal static float RecoveryTravel(float horizontalSpeed, float seconds) =>
        horizontalSpeed * (1f - MathF.Exp(-RecoveryHorizontalDrag * seconds)) / RecoveryHorizontalDrag;

    internal static LeviathanPose RecoveryPose(in LeviathanPose impact, float seconds, float depth)
    {
        float verticalDrag = -impact.VerticalSpeed / depth;
        float verticalFraction = MathF.Exp(-verticalDrag * seconds);
        float horizontalFraction = MathF.Exp(-RecoveryHorizontalDrag * seconds);
        float vy = impact.VerticalSpeed * verticalFraction;
        return new(-depth * (1f - verticalFraction), impact.Speed * horizontalFraction, vy,
            Lerp(-0.12f, impact.Pitch, verticalFraction), impact.Roll * horizontalFraction,
            Lerp(0.06f, impact.SpineArch, verticalFraction), 0f, impact.FlukePhase + seconds * 2.8f,
            Lerp(0.23f, impact.FlukeAmplitude, horizontalFraction));
    }

    internal static float ImpactEnergy(float bodyLength, float verticalSpeed)
    {
        float scale = bodyLength / ReferenceBodyLengthMeters;
        return 0.5f * ReferenceBodyMassKg * scale * scale * scale * verticalSpeed * verticalSpeed;
    }

    internal static LeviathanPose SwimPose(in LeviathanPose pose, float targetHeight, float speed, float seconds,
        float lateralBend = 0f)
    {
        float blend = 1f - MathF.Exp(-seconds * 2.2f);
        float height = Lerp(pose.Height, targetHeight, blend);
        return new(height, speed, seconds > 0f ? (height - pose.Height) / seconds : 0f,
            Lerp(pose.Pitch, 0f, blend), Lerp(pose.Roll, -lateralBend, blend),
            Lerp(pose.SpineArch, 0.07f, blend), lateralBend,
            MathF.IEEERemainder(pose.FlukePhase + seconds * (2.2f + speed * 0.21f), MathF.Tau), 0.26f);
    }

    internal static float Lerp(float start, float end, float t) => start + (end - start) * t;

    internal static float Smooth01(float value)
    {
        float t = Math.Clamp(value, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    internal static Vector2 UnitOr(Vector2 direction, Vector2 fallback)
    {
        float largest = MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));
        return largest > 0f ? Vector2.Normalize(direction / largest) : fallback;
    }

    internal static Vector2 Perpendicular(Vector2 direction) => new(-direction.Y, direction.X);

    internal static Vector2 Rotate(Vector2 direction, float radians)
    {
        var (sin, cos) = MathF.SinCos(radians);
        return new(cos * direction.X - sin * direction.Y, sin * direction.X + cos * direction.Y);
    }

    internal static void RequireFinite(Vector2 position, string name) =>
        LeviathanSettings.Require(float.IsFinite(position.X) && float.IsFinite(position.Y), name);
}
