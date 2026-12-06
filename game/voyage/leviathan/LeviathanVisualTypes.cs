using Godot;

internal readonly record struct LeviathanVisualPose(
    ulong Id, bool Visible, Vector3 LocalPosition, float YawRadians, float PitchRadians, float RollRadians,
    float BodyLengthMeters, float SpineArch, float LateralBend, float FlukePhase, float FlukeAmplitude,
    float Wetness, float BreachFoam, float Opacity, bool Airborne, float WaterlineLocalY,
    int ActionKind, float ActionProgress, Vector3 Velocity);

internal readonly record struct LeviathanSplashBurst(
    ulong Id, Vector2 ChartPosition, float StartClock, float DurationSeconds,
    float PeakHeightMeters, float BaseRadiusMeters, float Intensity, int BurstKind);

internal readonly record struct LeviathanRingVisualSpec(
    ulong Id, float ChartX, float ChartZ, float RadiusMeters, float HalfThicknessMeters,
    float Height, float Strength, float SprayIntensity, float SeedFraction, float Phase);

internal enum LeviathanBurstKind
{
    PreBreachBoil = 0,
    BreachErupt = 1,
    SplashdownCrown = 2,
    TailSlap = 3,
    BubbleNet = 4,
    BlowMist = 5,
}
