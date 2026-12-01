#nullable enable
using System.Text.Json.Serialization;

public enum KeeperItemId
{
    MarineRadio, Lantern, Keys, Telescope, Marlinspike, SpareValve, FuseBox, Spanner, BiscuitTin,
}

public enum KeeperItemLocation { Box, Held, Stowed, Parked, Hook, Suspended, Dropped }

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
