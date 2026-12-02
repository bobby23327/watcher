using Godot;
using System;

public partial class SupplyPickup : StaticBody3D
{
    internal BreakableSupplyCrate Source { get; private set; }
    internal string ItemId { get; private set; }

    internal void Configure(BreakableSupplyCrate source, string itemId)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        if (Source != null) throw new InvalidOperationException("A supply pickup already has a source.");
        (Source, ItemId) = (source, itemId);
        CollisionLayer = SupplyTargetRay.PickupLayer;
        CollisionMask = 0;
    }
}
