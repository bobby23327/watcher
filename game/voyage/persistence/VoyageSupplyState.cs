#nullable enable
using System;
using System.Collections.Immutable;
using System.IO;
using System.Text.Json.Serialization;

public enum SupplyDropStatus { Unresolved, Empty, Available, Claimed }

public readonly record struct SupplyBoxState(
    [property: JsonRequired] int Damage,
    [property: JsonRequired] SupplyDropStatus DropStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ItemId = null)
{
    internal const int BrokenDamage = 3;

    internal bool IsValid => Damage switch
    {
        > 0 and < BrokenDamage => DropStatus == SupplyDropStatus.Unresolved && ItemId == null,
        BrokenDamage when DropStatus == SupplyDropStatus.Empty => ItemId == null,
        BrokenDamage when DropStatus is SupplyDropStatus.Available or SupplyDropStatus.Claimed =>
            VoyageSupplyState.IsKnownItem(ItemId),
        _ => false,
    };
}

public sealed record VoyageSupplyState(
    [property: JsonRequired] int RunSeed,
    [property: JsonRequired] ImmutableSortedDictionary<string, int> Items,
    [property: JsonRequired] ImmutableSortedDictionary<string, SupplyBoxState> Boxes)
{
    internal const int StarterCards = 2;
    internal const string SaveCardId = "save_card";
    internal const string WatchBoxId = "watch_supply_crate";
    internal const string KittiwakeBoxId = "kittiwake_landing_crate";
    private const int MaximumSourceIdLength = 64;

    internal static VoyageSupplyState Start(int seed) => new(seed,
        ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal).Add(SaveCardId, StarterCards),
        ImmutableSortedDictionary.Create<string, SupplyBoxState>(StringComparer.Ordinal));

    internal int Count(string itemId) => Items.TryGetValue(itemId, out int count) ? count : 0;

    internal static bool IsKnownItem(string? itemId) => itemId == SaveCardId;

    internal static bool IsValidSourceId(string? sourceId)
    {
        if (sourceId is not { Length: > 0 and <= MaximumSourceIdLength } || sourceId[0] is < 'a' or > 'z') return false;
        foreach (char character in sourceId)
            if (character is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')) return false;
        return true;
    }

    internal void Validate()
    {
        if (RunSeed < 0 || Items == null || Boxes == null)
            throw new InvalidDataException("Voyage supplies require a nonnegative seed, inventory and crate records.");
        foreach (var (sourceId, box) in Boxes)
            if (!IsValidSourceId(sourceId) || !box.IsValid)
                throw new InvalidDataException($"Invalid supply crate record '{sourceId}'.");
        foreach (var (itemId, count) in Items)
            if (!IsKnownItem(itemId) || count <= 0 || count > AvailableCount(itemId))
                throw new InvalidDataException($"Invalid voyage inventory count for '{itemId}'.");
    }

    private int AvailableCount(string itemId)
    {
        int available = itemId == SaveCardId ? StarterCards : 0;
        foreach (var box in Boxes.Values)
            if (box.DropStatus == SupplyDropStatus.Claimed && box.ItemId == itemId) available++;
        return available;
    }
}
