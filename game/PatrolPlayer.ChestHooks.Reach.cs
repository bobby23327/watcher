using Godot;

public partial class PatrolPlayer
{
    private const float HookContactTolerance = .038f, HookGateTolerance = .070f, HookGateOpenProgress = .80f;
    private const float HookRegraspSeconds = .20f, HookRegraspTolerance = .023f, HookWithdrawSeconds = .32f;
    // A latched click gives the arm this long after the path ends to settle onto the seat before giving up.
    private const float HookSettleTimeout = .60f;
    private const float HookLiftedClearance = .064f, HookPassiveLift = .028f, HookLiftRecovery = .44f;
    // Fingers spread this much wider than the grip while approaching a hung item, closing over the last stretch.
    private const float HookOpenHandSpread = 1.7f, HookWristSettle = .11f;

    // Per-operation approach: an empty hand scoops up from below, a loaded hand lowers its item from above,
    // and an exchange swings wide so the outgoing item clears the hung one.
    private readonly record struct HookApproach(Vector3 Departure, Vector3 Entry, float Roll, float Seconds);
    private static readonly HookApproach TakeApproach = new(new(.040f, .060f, -.090f), new(.030f, -.026f, -.098f), .20f, .38f);
    private static readonly HookApproach HangApproach = new(new(.052f, .095f, -.080f), new(.012f, .070f, -.090f), .14f, .46f);
    private static readonly HookApproach ExchangeApproach = new(new(.062f, .085f, -.095f), new(.050f, .052f, -.110f), .28f, .50f);

    private static HookApproach ApproachFor(HookOperation operation) => operation switch
    {
        HookOperation.Hang => HangApproach,
        HookOperation.Exchange => ExchangeApproach,
        _ => TakeApproach
    };

    private void StartHookPhase(KeeperHand hand, HookReach reach, HookPhase phase)
    {
        reach.Start = reach.Current = HookFrame.AffineInverse() * Hands.PalmTransform(hand);
        reach.StartingShape = reach.Shape;
        reach.StartingEffort = HookReachEffort(hand);
        reach.Weight = 1;
        reach.Time = reach.Overrun = 0;
        reach.Phase = phase;
    }

    private ChestHook? AdvanceAimedHook(KeeperHand hand, float delta)
    {
        var reach = ReachOf(hand);
        if (HookHandRecovering(reach)) return null;
        var aimed = AimedHook(reach);
        var operation = aimed is { } target ? Hands.Operation(hand, target) : HookOperation.Busy;
        if (aimed is not { } hook || operation == HookOperation.Busy)
        {
            WithdrawHookHand(hand);
            return null;
        }
        if (reach.Phase != HookPhase.Reaching || reach.Target != hook || reach.Operation != operation)
        {
            if (reach.Phase == HookPhase.Idle) reach.Shape = Hands.GetHeld(hand) == null ? 0 : 1;
            StartHookPhase(hand, reach, HookPhase.Reaching);
            (reach.Target, reach.Operation, reach.Lifting) = (hook, operation, false);
        }
        var contact = HookSeat(hand, hook, operation);
        AdvanceHookArrival(hand, reach, contact, delta);
        if (reach.Latch != null) SettleLatchedHook(hand, reach, hook, delta);
        return CanTransferAtHook(operation) && reach.Time > HookGateOpenProgress &&
            HookPalmAt(hand, contact.WorldPalm, HookGateTolerance) ? hook : null;
    }

    private ChestHook? AimedHook(HookReach reach) =>
        _hookControlMode == ChestHookControlMode.PointAndClick ? reach.Latch : SelectedHook();

    private static bool HookHandRecovering(HookReach reach) => reach.Phase == HookPhase.Regrasping ||
        reach is { Phase: HookPhase.Withdrawing, Lifting: true } && reach.Time < HookLiftRecovery;

    private void SettleLatchedHook(KeeperHand hand, HookReach reach, ChestHook hook, float delta)
    {
        if (!CanTransferAtHook(reach.Operation)) WithdrawHookHand(hand);
        else if (HookReady(hand, reach)) CompleteHookReach(hand, hook);
        else if (reach.Time >= 1 && (reach.Overrun += delta) > HookSettleTimeout) WithdrawHookHand(hand);
    }

    private void AdvanceHookArrival(KeeperHand hand, HookReach reach, KeeperHandContact contact, float delta)
    {
        bool carrying = Hands.GetHeld(hand) != null;
        var approach = ApproachFor(reach.Operation);
        reach.Time = Mathf.MoveToward(reach.Time, 1, delta / approach.Seconds);
        var goal = HookFrame.AffineInverse() * contact.WorldPalm;
        var side = new Vector3(HookSide(hand), 1, 1);
        var palm = KeeperEquipmentPath.Approach(reach.Start, goal, approach.Departure * side, approach.Entry * side,
            reach.Time, HookSide(hand) * approach.Roll);
        reach.Current = SettleWrist(palm, hand, reach.Time);
        ShapeHookGrip(reach, contact, carrying);
    }

    // The wrist cocks slightly as the palm meets the hardware, then relaxes onto the seat.
    private static Transform3D SettleWrist(Transform3D palm, KeeperHand hand, float progress)
    {
        float settle = Mathf.Sin(Mathf.Pi * Mathf.SmoothStep(.62f, 1, progress));
        return palm with { Basis = palm.Basis * new Basis(Vector3.Right, HookSide(hand) * HookWristSettle * settle) };
    }

    private static void ShapeHookGrip(HookReach reach, KeeperHandContact contact, bool carrying)
    {
        reach.Grip = contact.Grip;
        if (carrying)
        {
            (reach.Radius, reach.Shape) = (contact.Radius, 1);
            return;
        }
        float close = Mathf.SmoothStep(.70f, 1, reach.Time);
        reach.Radius = contact.Radius * Mathf.Lerp(HookOpenHandSpread, 1, close);
        reach.Shape = Mathf.Lerp(reach.StartingShape, 1, Mathf.SmoothStep(.45f, 1, reach.Time));
    }

    private KeeperHandContact HookSeat(KeeperHand hand, ChestHook hook, HookOperation operation)
    {
        if (operation != HookOperation.Take) return Hands.HookContact(hand, hook);
        var item = Hands.OnHook(hook);
        var palm = item.GetGlobalTransformInterpolated() * item.Grip(hand);
        return new(palm, item.Profile.Grip, item.Profile.GripRadius, 0);
    }

    private bool HookReady(KeeperHand hand, HookReach reach)
    {
        if (reach.Phase != HookPhase.Reaching || reach.Target is not { } hook || reach.Time < 1 || !CanInspectHooks) return false;
        if (!CanTransferAtHook(reach.Operation) || Hands.Operation(hand, hook) != reach.Operation) return false;
        return HookPalmAt(hand, HookSeat(hand, hook, reach.Operation).WorldPalm, HookContactTolerance);
    }

    private static bool CanTransferAtHook(HookOperation operation) =>
        operation is HookOperation.Take or HookOperation.Hang or HookOperation.Exchange;

    private bool HookPalmAt(KeeperHand hand, Transform3D pose, float tolerance) =>
        Hands.PalmTransform(hand).Origin.DistanceSquaredTo(pose.Origin) <= tolerance * tolerance;

    private void CompleteHookReach(KeeperHand hand, ChestHook hook)
    {
        var reach = ReachOf(hand);
        ReleaseHookLatch(hand);
        if (reach.Operation == HookOperation.Exchange)
        {
            var mount = Hands.HookMount(hook);
            var fit = mount.GetGlobalTransformInterpolated().AffineInverse() * Hands.OnHook(hook).GetGlobalTransformInterpolated();
            Hands.TransferAtHook(hand, hook);
            Hands.HoldHookPickup(hand, mount, fit);
            StartHookPhase(hand, reach, HookPhase.Regrasping);
            return;
        }
        Hands.TransferAtHook(hand, hook);
        StartHookPhase(hand, reach, HookPhase.Withdrawing);
        reach.Lifting = reach.Operation == HookOperation.Take;
    }

    private void ReleaseHookButton(KeeperHand hand)
    {
        ReachOf(hand).Sources = HookUseSource.None;
        WithdrawHookHand(hand);
    }

    private void WithdrawHookHand(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        ReleaseHookLatch(hand);
        if (reach.Phase != HookPhase.Reaching) return;
        StartHookPhase(hand, reach, HookPhase.Withdrawing);
    }

    // A click owns the hand only until its operation ends; hold mode keeps the hand aimed while the button is down.
    private void ReleaseHookLatch(KeeperHand hand)
    {
        if (ReachOf(hand).Latch == null) return;
        ReachOf(hand).Latch = null;
        if (_hookHand == hand) _hookHand = null;
    }

    private void ResetHookHand(KeeperHand hand)
    {
        Hands.SeatHookPickup(hand, moving: true);
        var reach = ReachOf(hand);
        (reach.Sources, reach.Latch, reach.Phase) = (HookUseSource.None, null, HookPhase.Idle);
        if (_hookHand == hand) _hookHand = null;
    }

    private static float HookSide(KeeperHand hand) => hand == KeeperHand.Left ? -1 : 1;

    internal float HookReachEffort(KeeperHand hand) => ReachOf(hand) switch
    {
        { Phase: HookPhase.Reaching } reach => Mathf.Lerp(reach.StartingEffort, 1, Mathf.SmoothStep(0, .70f, reach.Time)),
        { Phase: HookPhase.Regrasping } => 1,
        { Phase: HookPhase.Withdrawing } reach => reach.StartingEffort * reach.Weight,
        _ => 0
    };

    internal KeeperEquipmentPose? InspectHand(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        if (reach.Phase == HookPhase.Idle) return null;
        return new(HookFrame * reach.Current, reach.Weight, reach.Grip, reach.Radius, reach.Shape);
    }
}
