using Godot;

public partial class PatrolPlayer
{
    // After taking an item the hand dips briefly under its weight and recovers, as if judging the load.
    private const float HookWeighDip = .016f, HookWeighTilt = .07f, HookWeighStart = .30f, HookWeighEnd = .86f;

    private ChestHook? AdvanceReleasedHookHand(KeeperHand hand, float delta)
    {
        var reach = ReachOf(hand);
        if (reach.Phase == HookPhase.Regrasping)
        {
            AdvanceHookRegrasp(hand, reach, delta);
            return reach.Target;
        }
        if (reach.Phase != HookPhase.Withdrawing) return null;
        reach.Time = Mathf.MoveToward(reach.Time, 1, delta / HookWithdrawSeconds);
        float lift = reach.Lifting ? HookLiftedClearance : HookPassiveLift * reach.StartingEffort;
        float clearance = Mathf.Lerp(.025f, .094f, reach.StartingEffort);
        var palm = KeeperEquipmentPath.Clear(reach.Start, HookSide(hand), reach.Time, lift, clearance);
        reach.Current = reach.Lifting ? WeighTakenItem(palm, hand, reach.Time) : palm;
        reach.Weight = KeeperEquipmentPath.ReturnWeight(reach.Time);
        RelaxWithdrawingGrip(hand, reach);
        if (reach.Time == 1) reach.Phase = HookPhase.Idle;
        return reach.Lifting && reach.Time < .52f ? reach.Target : null;
    }

    private static Transform3D WeighTakenItem(Transform3D palm, KeeperHand hand, float progress)
    {
        float weigh = Mathf.Sin(Mathf.Pi * Mathf.SmoothStep(HookWeighStart, HookWeighEnd, progress));
        palm.Origin.Y -= HookWeighDip * weigh;
        palm.Basis = new Basis(Vector3.Right, -HookWeighTilt * weigh) * palm.Basis;
        return palm;
    }

    private void RelaxWithdrawingGrip(KeeperHand hand, HookReach reach)
    {
        var item = Hands.GetHeld(hand);
        if (item != null) (reach.Grip, reach.Radius, reach.Shape) = (item.Profile.Grip, item.Profile.GripRadius, 1);
        else reach.Shape = reach.StartingShape * (1 - Mathf.SmoothStep(0, .68f, reach.Time));
    }

    private void AdvanceHookRegrasp(KeeperHand hand, HookReach reach, float delta)
    {
        if (Hands.HookPickupContact(hand) is not { } contact)
        {
            StartHookPhase(hand, reach, HookPhase.Withdrawing);
            return;
        }
        reach.Time = Mathf.MoveToward(reach.Time, 1, delta / HookRegraspSeconds);
        var goal = HookFrame.AffineInverse() * contact.WorldPalm;
        var release = new Vector3(0, .02f, -.057f);
        var closing = new Vector3(HookSide(hand) * .025f, -.019f, -.056f);
        reach.Current = KeeperEquipmentPath.Approach(reach.Start, goal, release, closing, reach.Time, HookSide(hand) * .16f);
        float close = Mathf.SmoothStep(.45f, 1, reach.Time);
        (reach.Grip, reach.Radius) = (contact.Grip, contact.Radius * Mathf.Lerp(HookOpenHandSpread, 1, close));
        reach.Shape = .24f + .76f * close;
        if (reach.Time < 1 || !HookPalmAt(hand, contact.WorldPalm, HookRegraspTolerance)) return;
        Hands.SeatHookPickup(hand);
        StartHookPhase(hand, reach, HookPhase.Withdrawing);
        reach.Lifting = true;
    }
}
