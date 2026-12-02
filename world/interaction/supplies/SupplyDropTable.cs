using Godot;
using Godot.Collections;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

[GlobalClass]
public partial class SupplyDropTable : Resource
{
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int EmptyWeight { get; set; } = 1;
    [Export] public Array<SupplyDropOption> Items { get; set; } = [];

    internal int Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(EmptyWeight);
        ArgumentNullException.ThrowIfNull(Items);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int total = EmptyWeight;
        foreach (var item in Items)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (!VoyageSupplyState.IsKnownItem(item.ItemId))
                throw new InvalidOperationException($"Unknown supply item {item.ItemId}.");
            ArgumentNullException.ThrowIfNull(item.Pickup);
            ArgumentOutOfRangeException.ThrowIfNegative(item.Weight);
            if (!ids.Add(item.ItemId)) throw new InvalidOperationException($"Duplicate supply drop {item.ItemId}.");
            total = checked(total + item.Weight);
        }
        if (total == 0) throw new InvalidOperationException("A supply drop table needs a positive total weight.");
        return total;
    }

    internal SupplyBoxState Resolve(int runSeed, string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        int total = Validate();
        var data = Encoding.UTF8.GetBytes(FormattableString.Invariant($"{runSeed}:{sourceId}"));
        ulong sample = BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(data));
        int roll = (int)(sample % (uint)total);
        if (roll < EmptyWeight) return new(SupplyBoxState.BrokenDamage, SupplyDropStatus.Empty);
        roll -= EmptyWeight;
        foreach (var item in Items)
        {
            if (roll < item.Weight) return new(SupplyBoxState.BrokenDamage, SupplyDropStatus.Available, item.ItemId);
            roll -= item.Weight;
        }
        throw new InvalidOperationException("The supply drop roll exceeded its validated weights.");
    }

    internal PackedScene PickupFor(string itemId)
    {
        foreach (var item in Items)
            if (string.Equals(item.ItemId, itemId, StringComparison.Ordinal)) return item.Pickup;
        throw new InvalidOperationException($"No pickup is configured for saved supply {itemId}.");
    }
}
