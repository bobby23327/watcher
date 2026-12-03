using Godot;
using System;

public partial class RustedBox
{
    private const float PryReach = 1.6f, PryFacing = .62f, HoldReach = 1.9f, HoldFacing = .30f;
    private const float ItemReach = 1.5f, ItemFacing = .80f;

    internal Vector3 LipPoint => ToGlobal(_wedgeRest.Origin);

    internal PatrolInteractionChoice Choice(PatrolPlayer player, KeeperHand? spikeHand)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (State == RustedBoxState.Open) return ItemChoice(player);
        if (spikeHand is not { } hand || State != RustedBoxState.Closed) return default;
        var aim = PryAim(player, _focusId);
        return TryPryTool(player, hand, aim, out _) ? aim : default;
    }

    internal bool CanTake(PatrolPlayer player, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        return State == RustedBoxState.Open && Holds(item) &&
            CanSeeItem(player, ItemAim(player, item, ""), item.GlobalPosition);
    }

    private PatrolInteractionChoice ItemChoice(PatrolPlayer player)
    {
        float range = ItemReach + _itemRadiusFromLip;
        if (player.Lens.GlobalPosition.DistanceSquaredTo(LipPoint) > range * range) return default;
        PatrolInteractionChoice best = default;
        foreach (var item in _contents)
        {
            var aim = ItemAim(player, item, _itemFocusIds[item]);
            if (aim.Outranks(best) && CanSeeItem(player, aim, item.GlobalPosition)) best = aim;
        }
        return best;
    }

    private static PatrolInteractionChoice ItemAim(PatrolPlayer player, HandheldItem item, string stableId) =>
        PatrolInteractionChoice.Aim(PatrolInteractionKind.TakeBoxItem, item, item.GlobalPosition, player.Lens, stableId);

    private PatrolInteractionChoice PryAim(PatrolPlayer player, string stableId = "") =>
        PatrolInteractionChoice.Aim(PatrolInteractionKind.PryRustedBox, this, LipPoint, player.Lens, stableId);

    private bool TryPryTool(PatrolPlayer player, KeeperHand hand, PatrolInteractionChoice aim, out MarlinspikeItem spike)
    {
        spike = player.Hands.GetHeld(hand) as MarlinspikeItem;
        return spike != null && State == RustedBoxState.Closed && LidSettled &&
            CanWorkOnFoot(player) && player.Hands.CanLoanMarlinspike(hand, spike) &&
            player.HandActions.IsFree(KeeperHand.Left) && player.HandActions.IsFree(KeeperHand.Right) &&
            CanSeeLip(player, aim, PryReach, PryFacing) && CanLoadShaft(player, spike, hand);
    }

    private bool CanLoadShaft(PatrolPlayer player, MarlinspikeItem spike, KeeperHand hand)
    {
        var wedge = _wedge.GlobalTransform;
        float loadedAngle = Mathf.Lerp(SeatAngle, JerkAngle, GiveShare + LoadShare);
        return CanGripShaft(player, spike, hand, wedge * Lever(spike, hand, SeatAngle, 0)) &&
            CanGripShaft(player, spike, hand, wedge * Lever(spike, hand, loadedAngle, 0));
    }

    private static bool CanWorkOnFoot(PatrolPlayer player) => player.HasControlInput && !player.InspectingHooks &&
        !player.Piloting && !player.PresentingBoatTransfer && player.CurrentMedium == SurveyWalker.Medium.Land &&
        player.CurrentMovement != PatrolPlayer.Movement.Climbing;

    private bool CanSeeLip(PatrolPlayer player, PatrolInteractionChoice aim, float range, float facing) =>
        Within(aim, range, facing) && ToLocal(player.GlobalPosition).Z < _wedgeRest.Origin.Z &&
        SightClear(player, LipPoint);

    private bool CanSeeItem(PatrolPlayer player, PatrolInteractionChoice aim, Vector3 point) =>
        aim.HasLiveTarget && Within(aim, ItemReach, ItemFacing) && SightClear(player, point);

    private static bool Within(PatrolInteractionChoice aim, float range, float facing) =>
        aim.DistanceSquared <= range * range && aim.Facing >= facing;

    private bool SightClear(PatrolPlayer player, Vector3 point)
    {
        var excluded = new Godot.Collections.Array<Rid> { player.GetRid() };
        using var exclusions = (Godot.Collections.Array)excluded;
        using var query = PhysicsRayQueryParameters3D.Create(player.Lens.GlobalPosition, point, player.CollisionMask, excluded);
        query.HitFromInside = true;
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0;
    }
}
