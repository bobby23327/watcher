#nullable enable
using System.Text.Json.Serialization;

public enum KeeperItemId
{
    MarineRadio, Lantern, Keys, Telescope, Marlinspike, SpareValve, FuseBox, Spanner, BiscuitTin, FieldDressing, Compass,
}

public enum KeeperItemLocation { Box, Held, Stowed, Parked, Hook, Suspended, Dropped, Consumed }

internal static class KeeperItemKinds
{
    internal static bool IsTreatment(this KeeperItemId id) => id == KeeperItemId.FieldDressing;
    internal static bool IsAddedAfterInitialKeeperSave(this KeeperItemId id) =>
        id is KeeperItemId.FieldDressing or KeeperItemId.Compass;

    internal static bool IsSalvage(this KeeperItemId id) => id.IsTreatment() ||
        id is KeeperItemId.SpareValve or KeeperItemId.FuseBox or KeeperItemId.Spanner or KeeperItemId.BiscuitTin;
}

public sealed partial record KeeperVoyageState(
    [property: JsonRequired] bool BoxOpen,
    [property: JsonRequired] KeeperSavedItem[] Items);

public sealed record KeeperSavedItem(
    [property: JsonRequired] KeeperItemId Id,
    [property: JsonRequired] KeeperItemLocation Location,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] KeeperHand? Hand = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] KeeperHand? HolsterSide = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChestHook? Hook = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ParkedOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] KeeperSavedDrop? Drop = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Lit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TelescopeFilter? Filter = null);

public readonly record struct KeeperSavedRotation(
    [property: JsonRequired] float X,
    [property: JsonRequired] float Y,
    [property: JsonRequired] float Z,
    [property: JsonRequired] float W);

public sealed record KeeperSavedDrop(
    [property: JsonRequired] VoyageSavePosition Position,
    [property: JsonRequired] KeeperSavedRotation Rotation,
    [property: JsonRequired] VoyageSaveVelocity LinearVelocity,
    [property: JsonRequired] VoyageSaveVelocity AngularVelocity,
    [property: JsonRequired] bool BoatRelative,
    [property: JsonRequired] bool Sleeping);
