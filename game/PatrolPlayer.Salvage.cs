using System;
using Godot;

public partial class PatrolPlayer
{
    internal bool TryDropSalvage(KeeperHand hand, HandheldItem expected) =>
        _interaction?.QueueSalvageDrop(hand, expected) == true;

    internal void PresentSalvagePickup(KeeperHand hand, bool afloat) => _keeper.PresentSalvagePickup(hand, afloat);
    internal void CancelSalvagePickup() => _keeper?.CancelSalvagePickup();

    internal KeeperVoyageState CaptureKeeper() => _interaction?.CaptureKeeper();
    internal PatrolBoxSalvage.RestorePlan PrepareKeeper(KeeperVoyageState keeper) => keeper == null ? null :
        (_interaction ?? throw new InvalidOperationException("Keeper restoration requires a bound patrol.")).PrepareKeeper(keeper);
    internal void RebaseSalvage(Vector3 shift) => _interaction?.RebaseSalvage(shift);
}
