#nullable enable
using System.Text.Json.Serialization;

public enum OffshoreCanisterProgress { Unfound, ChartRecovered, RecordRead }

public sealed record OffshoreVoyageState(
    [property: JsonRequired] ulong WorldSeed,
    [property: JsonRequired] int StormCycle,
    [property: JsonRequired] double StormCycleStartedAt,
    [property: JsonRequired] bool StormArmed,
    [property: JsonRequired] double StormHighSeconds,
    [property: JsonRequired] double StormLowSeconds,
    [property: JsonRequired] ulong[] CollectedIds,
    [property: JsonRequired] OffshoreRetiringItem[] RetiringItems,
    [property: JsonRequired] int BoatCondition,
    [property: JsonRequired] int RepairParts,
    [property: JsonRequired] float PropellerFouling,
    [property: JsonRequired] OffshoreCanisterProgress CanisterProgress,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OffshoreWeatherResume? WeatherResume = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OffshoreDriftState? Drift = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? PendingCanisterId = null)
{
    internal const int MaximumBoatCondition = 100;
    internal const int MaximumRepairParts = 3;
    internal const int MaximumRetiringItems = 10;
    private const int StormChartCellsPerAxis = 32;
    private const int MaximumCollectedPerCell = 6;
    internal const int MaximumCollectedIds =
        StormChartCellsPerAxis * StormChartCellsPerAxis * MaximumCollectedPerCell + MaximumRetiringItems;
}

public sealed record OffshoreDriftState(
    [property: JsonRequired] bool StormActive,
    [property: JsonRequired] float WindX,
    [property: JsonRequired] float WindZ,
    [property: JsonRequired] OffshoreDriftSource[] Sources);

public readonly record struct OffshoreDriftSource(
    [property: JsonRequired] ulong Id,
    [property: JsonRequired] double ReleasedAt,
    [property: JsonRequired] float X,
    [property: JsonRequired] float Z,
    [property: JsonRequired] float WindX,
    [property: JsonRequired] float WindZ,
    [property: JsonRequired] double TideHour);

public sealed record OffshoreRetiringItem(
    [property: JsonRequired] ulong Id,
    [property: JsonRequired] int Kind,
    [property: JsonRequired] double ChartX,
    [property: JsonRequired] double ChartZ,
    [property: JsonRequired] float Radius,
    [property: JsonRequired] float Yaw,
    [property: JsonRequired] double Epoch,
    bool ContainerSalvaged = false);
