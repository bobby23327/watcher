#nullable enable
using Godot;
using System.Text.Json.Serialization;

public readonly record struct VoyageSavePosition(
    [property: JsonRequired] double X,
    [property: JsonRequired] float Y,
    [property: JsonRequired] double Z);

public readonly record struct VoyageSaveVelocity(
    [property: JsonRequired] float X,
    [property: JsonRequired] float Y,
    [property: JsonRequired] float Z);

public readonly record struct VoyageDeckFeet(
    [property: JsonRequired] float X,
    [property: JsonRequired] float Y,
    [property: JsonRequired] float Z)
{
    internal Vector3 LocalPosition => new(X, Y, Z);
}

public enum VoyageSaveMooring { Free, Anchored, Tied, TiedToBuoy }
public enum VoyageSavePropulsion { Stalled, Recovering }

public enum VoyageSaveWiperMode { Off, Auto, Low, High }

public sealed record VoyagePlayerState(
    [property: JsonRequired] VoyageSavePosition Position,
    [property: JsonRequired] float Yaw,
    [property: JsonRequired] float Pitch,
    [property: JsonRequired] VoyageSaveVelocity Velocity,
    [property: JsonRequired] bool Driving,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageDeckFeet? DeckFeet = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? Health = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? KeeperSecondsSinceDamage = null);

public sealed record VoyageBoatState(
    [property: JsonRequired] VoyageSavePosition Position,
    [property: JsonRequired] float Yaw,
    [property: JsonRequired] VoyageSaveVelocity Velocity,
    [property: JsonRequired] VoyageSaveMooring Mooring,
    [property: JsonRequired] double AnchorX,
    [property: JsonRequired] double AnchorZ,
    [property: JsonRequired] float AnchorLength,
    string? TiedBerthId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageHullMotionState? Motion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageBuoyMooringState? BuoyMooring = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageBoatEquipmentState? Equipment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyagePropulsionState? Propulsion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? HullCondition = null);

public sealed record VoyagePropulsionState(
    [property: JsonRequired] VoyageSavePropulsion Stage,
    [property: JsonRequired] float RemainingSeconds)
{
    internal VoyageBoatFault Resolve() => Stage switch
    {
        VoyageSavePropulsion.Stalled => new(VoyageBoatFaultStage.Stalled, RemainingSeconds),
        VoyageSavePropulsion.Recovering => new(VoyageBoatFaultStage.Recovering, RemainingSeconds),
        _ => throw new System.IO.InvalidDataException("The saved propulsion stage is unknown."),
    };

    internal static VoyagePropulsionState? Capture(VoyageBoatFault fault) => fault.Stage switch
    {
        VoyageBoatFaultStage.Ready => null,
        VoyageBoatFaultStage.Stalled => new(VoyageSavePropulsion.Stalled, fault.RemainingSeconds),
        VoyageBoatFaultStage.Recovering => new(VoyageSavePropulsion.Recovering, fault.RemainingSeconds),
        _ => throw new System.ArgumentOutOfRangeException(nameof(fault)),
    };
}

public sealed record VoyageBuoyMooringState(
    [property: JsonRequired] string LayoutRevision,
    [property: JsonRequired] string BuoyId,
    [property: JsonRequired] float RopeLength)
{
    internal const float MinimumRopeLength = 2.5f;
    internal const float MaximumRopeLength = 6f;
}

public sealed record VoyageBoatEquipmentState(
    [property: JsonRequired] bool EngineRunning,
    [property: JsonRequired] VoyageSaveWiperMode WiperMode,
    [property: JsonRequired] bool DefrostEnabled,
    [property: JsonRequired] bool SearchlightEnabled,
    [property: JsonRequired] float SearchlightYawRadians,
    [property: JsonRequired] float SearchlightPitchRadians,
    [property: JsonRequired] float BilgeLiters,
    [property: JsonRequired] float FuelLiters,
    [property: JsonRequired] float OilTemperatureC,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TunedBeaconId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BilgeAutoPumpActive = null)
{
    internal const float FuelCapacityLiters = 120f;

    public static VoyageBoatEquipmentState Default { get; } =
        new(true, VoyageSaveWiperMode.Auto, false, false, 0f, 0f, 0f, FuelCapacityLiters, 20f);
}

public sealed record VoyageHullMotionState(
    [property: JsonRequired] float Pitch,
    [property: JsonRequired] float Roll,
    [property: JsonRequired] VoyageSaveVelocity AngularVelocity);

public sealed record VoyageEnvironmentState(
    [property: JsonRequired] double MinuteOfDay,
    [property: JsonRequired] int WeatherPreset,
    double PlaybackSeconds = 0d,
    double WaveSeconds = 0d,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageStoryTimeState? StoryTime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageCloudWallState? CloudWall = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageHillState? OceanHills = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OffshoreWeatherResume? WeatherResume = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MagneticStoryOverride[]? MagneticOverrides = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? CloudClockSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? AuroraClockSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? LastMajorStormEndedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageClimateShowerState? ClimateShowers = null);

public sealed record VoyageCloudWallState(
    [property: JsonRequired] float FromDegrees,
    [property: JsonRequired] double InitialPlaneMeters,
    [property: JsonRequired] float SpeedMetersPerSecond,
    [property: JsonRequired] int Seed,
    [property: JsonRequired] double AgeSeconds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FormationSeconds = 0d);

public sealed record VoyageClimateShowerState(
    [property: JsonRequired] int LastWindowIndex,
    [property: JsonRequired] double OffsetSeconds,
    [property: JsonRequired] VoyageClimateShowerLease[] Leases);

public sealed record VoyageClimateShowerLease(
    [property: JsonRequired] int WindowIndex,
    [property: JsonRequired] int Seed,
    [property: JsonRequired] double BirthPlaybackSeconds,
    [property: JsonRequired] double LifetimeSeconds,
    [property: JsonRequired] double AnchorX,
    [property: JsonRequired] double AnchorZ,
    [property: JsonRequired] float RainCapacity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? DissipationStartedAt = null);

public sealed record VoyageStoryTimeState(
    [property: JsonRequired] double MinuteOfDay,
    [property: JsonRequired] double LunarPhase);

public sealed record VoyageSnapshot(
    [property: JsonRequired] VoyagePlayerState Player,
    [property: JsonRequired] VoyageBoatState Boat,
    [property: JsonRequired] string LastSafeBerthId,
    [property: JsonRequired] VoyageEnvironmentState Environment,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageJournalState? Journal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OffshoreVoyageState? Offshore = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] KeeperVoyageState? Keeper = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageSupplyState? Supplies = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EvacuationLanternClutchEngaged = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EvacuationEmergencyBreakerClosed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? EvacuationElapsedSeconds = null)
{
    internal OffshoreWeatherResume? FormalWeatherResume => Environment.WeatherResume ?? Offshore?.WeatherResume;
}

internal sealed record VoyageKeeperCheckpoint(VoyageSnapshot Snapshot, long PunchSequence = 0);
