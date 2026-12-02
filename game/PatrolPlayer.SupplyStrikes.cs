public partial class PatrolPlayer
{
    internal bool CanSwingMarlinspike(KeeperHand hand, MarlinspikeItem item) =>
        HasControlInput && !Piloting && !PresentingBoatTransfer && !InspectingHooks &&
        CurrentMedium == Medium.Land && CurrentMovement != Movement.Climbing &&
        (_interaction?.AllowsHandInput ?? true) && !Hands.IsStowed(hand) && !item.TopLevel &&
        Hands.GetHeld(hand) == item && Hands.GetEquipped(hand) == item && !TryGetDeviceHand(hand, out _);
}
