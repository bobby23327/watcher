using Godot;
using Watcher.Domain.Voyage;

internal readonly record struct BoatHandlingContext(
    float Delta,
    float AheadSpeed,
    float ThroughWaterSpeed,
    float Throttle,
    float PropellerGrip,
    float BowWaveLoad,
    float ForwardWaterSlope,
    float SideWaterSlope,
    float HullRollRadians,
    float BaseMass,
    Vector2 ForwardXZ,
    Vector3 WorldPosition,
    float RogueBackSlopeFactor,
    float RogueCrestFactor,
    float RogueBroadsideAlignment);

internal readonly record struct BoatHandlingAdjustment(
    WaveRhythmPhase Phase,
    float ForwardAccelerationMps2,
    float DragReliefFraction,
    float RollTorqueScale,
    float YawTorqueScale,
    float SurfIntensity01,
    float QuarteringCut01,
    float HeadSlamPenalty01,
    float BeamBroach01,
    float RecommendedFovOffsetDeg,
    float SprayBoost01,
    float HelmKick01)
{
    internal static BoatHandlingAdjustment Combine(in BoatHandlingAdjustment a, in BoatHandlingAdjustment b) => new(
        Phase: b.Phase != WaveRhythmPhase.Neutral ? b.Phase : a.Phase,
        ForwardAccelerationMps2: a.ForwardAccelerationMps2 + b.ForwardAccelerationMps2,
        DragReliefFraction: Mathf.Clamp(Mathf.Max(a.DragReliefFraction, b.DragReliefFraction), 0f, 0.78f),
        RollTorqueScale: a.RollTorqueScale + b.RollTorqueScale,
        YawTorqueScale: a.YawTorqueScale + b.YawTorqueScale,
        SurfIntensity01: Mathf.Clamp(Mathf.Max(a.SurfIntensity01, b.SurfIntensity01), 0f, 1f),
        QuarteringCut01: Mathf.Clamp(Mathf.Max(a.QuarteringCut01, b.QuarteringCut01), 0f, 1f),
        HeadSlamPenalty01: Mathf.Clamp(Mathf.Max(a.HeadSlamPenalty01, b.HeadSlamPenalty01), 0f, 1f),
        BeamBroach01: Mathf.Clamp(Mathf.Max(a.BeamBroach01, b.BeamBroach01), 0f, 1f),
        RecommendedFovOffsetDeg: Mathf.Clamp(a.RecommendedFovOffsetDeg + b.RecommendedFovOffsetDeg, -2f, 6f),
        SprayBoost01: Mathf.Clamp(Mathf.Max(a.SprayBoost01, b.SprayBoost01), 0f, 1f),
        HelmKick01: Mathf.Clamp(Mathf.Max(a.HelmKick01, b.HelmKick01), 0f, 1f));
}

internal interface IBoatHandlingModifier
{
    string Id { get; }
    bool Enabled { get; set; }
    BoatHandlingAdjustment Evaluate(in BoatHandlingContext context);
    void Reset();
}
