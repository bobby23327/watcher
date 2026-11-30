using Godot;
using System;

internal enum ChestHookControlMode { HoldToSelect, PointAndClick }

public partial class PatrolPlayer
{
    private const string InspectHooks = "keeper_inspect_hooks";
    private const float HookLookSeconds = .34f, HookContactTolerance = .038f, HookGateTolerance = .070f;
    private const float HookTakeSeconds = .38f, HookHangSeconds = .46f, HookExchangeSeconds = .50f;
    private const float HookRegraspSeconds = .20f, HookRegraspTolerance = .023f, HookWithdrawSeconds = .32f;
    private const float SelectionHysteresis = .055f, HookOuterReach = .55f;
    private enum HookPhase { Idle, Reaching, Withdrawing, Regrasping }
    private sealed class HookReach
    {
        public HookPhase Phase;
        public HookOperation Operation;
        public ChestHook? Target;
        public Transform3D Start, Current;
        public KeeperGrip Grip;
        public float Time, Radius, Shape, StartingShape, StartingEffort, Weight;
        public bool Pressed, Lifting;
    }

    private readonly HookReach[] _reaches = [new(), new()];
    private KeeperHand? _hookHand;
    private ChestHook? _pointedHook;
    private bool _hookPointerMoved;
    private float _hookCursorX, _hookView;
    private Label _hookHint;
    internal bool InspectingHooks { get; private set; }
    internal ChestHookControlMode HookControlMode { get; set; } = ChestHookControlMode.HoldToSelect;
    internal event System.Action ChestHookModeChanged;
    private bool CanInspectHooks => HasControlInput && !Piloting && !_climb.Active &&
        _interaction?.CarryingBoatHook != true &&
        CurrentMedium == Medium.Land && (_interaction?.AllowsHandInput ?? true);
    private Transform3D HookFrame => Hands.HookRack.GetGlobalTransformInterpolated();

    private bool ReceiveHookInput(InputEvent input, bool enabled)
    {
        if (input.IsAction(InspectHooks))
        {
            if (!InspectingHooks && !(enabled && CanInspectHooks)) return false;
            if (input.IsActionReleased(InspectHooks)) CloseChestHooks();
            else if (!InspectingHooks && input.IsActionPressed(InspectHooks)) OpenChestHooks();
            return true;
        }
        if (!InspectingHooks) return false;
        _handInput.Receive(input, false, this);
        _interaction?.Receive(input, false);
        if (input is InputEventMouseMotion move) MoveHookPointer(move.Position.X);
        if (input is InputEventMouseButton button && button.ButtonIndex is MouseButton.Left or MouseButton.Right)
        {
            MoveHookPointer(button.Position.X);
            var hand = button.ButtonIndex == MouseButton.Left ? KeeperHand.Left : KeeperHand.Right;
            if (button.Pressed) BeginHookReach(hand);
            else EndHookReach(hand);
        }
        return true;
    }

    private void OpenChestHooks()
    {
        _interaction?.Cancel();
        _handInput.Cancel(this);
        InspectingHooks = true;
        ChestHookModeChanged?.Invoke();
        var center = GetViewport().GetVisibleRect().GetCenter();
        _hookCursorX = center.X;
        _pointedHook = null;
        _hookPointerMoved = true;
        GetViewport().WarpMouse(center);
        _hookHint.Visible = true;
        UpdateHookHint();
    }

    private void CloseChestHooks()
    {
        if (!InspectingHooks) return;
        InspectingHooks = false;
        _hookHint.Visible = false;
        _hookHand = null;
        ReleaseHookButton(KeeperHand.Left);
        ReleaseHookButton(KeeperHand.Right);
        _handInput.Reconcile();
        ChestHookModeChanged?.Invoke();
    }

    private void BeginHookReach(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        if (reach.Pressed) return;
        reach.Pressed = true;
        if (_hookHand is { } previous && previous != hand) WithdrawHookHand(previous);
        _hookHand = hand;
    }

    private void EndHookReach(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        if (!reach.Pressed) return;
        reach.Pressed = false;
        if (_hookHand != hand) return;
        if (SelectedHook() is { } hook && reach.Target == hook && HookReady(hand, reach)) CompleteHookReach(hand, hook);
        else WithdrawHookHand(hand);
        var other = hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
        _hookHand = ReachOf(other).Pressed ? other : null;
        UpdateHookHint();
    }

    private HookReach ReachOf(KeeperHand hand) => _reaches[KeeperHands.Slot(hand)];

    private void MoveHookPointer(float x)
    {
        if (Mathf.IsEqualApprox(x, _hookCursorX)) return;
        _hookCursorX = x;
        _hookPointerMoved = true;
    }

    private ChestHook? SelectedHook()
    {
        if (_hookView < .85f) return null;
        if (!_hookPointerMoved) return _pointedHook;
        _hookPointerMoved = false;
        return _pointedHook = ProjectHookPointer();
    }

    private ChestHook? ProjectHookPointer()
    {
        var hooks = ChestHooks.All;
        Span<float> x = stackalloc float[hooks.Length];
        for (int i = 0; i < hooks.Length; i++)
            x[i] = Lens.UnprojectPosition(Hands.HookMount(hooks[i]).GetGlobalTransformInterpolated().Origin).X;
        float last = x[^1] - x[^2], first = x[1] - x[0];
        if (_hookCursorX < x[0] - first * HookOuterReach || _hookCursorX > x[^1] + last * HookOuterReach) return null;
        var previous = _hookHand is { } hand && ReachOf(hand).Phase == HookPhase.Reaching ? ReachOf(hand).Target : null;
        if (previous is { } held && InHookCell(x, (int)held, SelectionHysteresis)) return held;
        for (int i = 0; i < hooks.Length; i++)
            if (InHookCell(x, i, 0)) return hooks[i];
        return null;
    }

    // Cells split at midpoints between neighbouring hooks; outer cells are bounded by the reach test above.
    private bool InHookCell(ReadOnlySpan<float> x, int index, float hysteresis)
    {
        float low = index == 0 ? float.NegativeInfinity : (x[index - 1] + x[index]) * .5f;
        float high = index == x.Length - 1 ? float.PositiveInfinity : (x[index] + x[index + 1]) * .5f;
        float spacing = index == 0 ? x[1] - x[0] : x[index] - x[index - 1];
        float margin = hysteresis * spacing;
        return _hookCursorX >= low - margin && _hookCursorX <= high + margin;
    }

    private void StartHookPhase(KeeperHand hand, HookReach reach, HookPhase phase)
    {
        reach.Start = reach.Current = HookFrame.AffineInverse() * Hands.PalmTransform(hand);
        reach.StartingShape = reach.Shape;
        reach.StartingEffort = HookReachEffort(hand);
        reach.Weight = 1;
        reach.Time = 0;
        reach.Phase = phase;
    }

    private void AdvanceHookReach(float delta)
    {
        if (!InspectingHooks && ReachOf(KeeperHand.Left).Phase == HookPhase.Idle &&
            ReachOf(KeeperHand.Right).Phase == HookPhase.Idle) return;
        if (!CanInspectHooks)
        {
            ResetHookHand(KeeperHand.Left);
            ResetHookHand(KeeperHand.Right);
            Hands.AnimateGates(null, 1);
            return;
        }
        var leftGate = AdvanceReleasedHookHand(KeeperHand.Left, delta);
        var rightGate = AdvanceReleasedHookHand(KeeperHand.Right, delta);
        var opened = _hookHand is { } hand ? AdvanceAimedHook(hand, delta) : null;
        opened ??= leftGate ?? rightGate;
        Hands.AnimateGates(opened, delta);
        if (InspectingHooks) UpdateHookHint();
    }

    private ChestHook? AdvanceAimedHook(KeeperHand hand, float delta)
    {
        var reach = ReachOf(hand);
        if (reach.Phase == HookPhase.Regrasping || reach is { Phase: HookPhase.Withdrawing, Lifting: true, Time: < .44f }) return null;
        if (SelectedHook() is not { } hook)
        {
            WithdrawHookHand(hand);
            return null;
        }
        var operation = Hands.Operation(hand, hook);
        if (operation == HookOperation.Busy)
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
        return CanTransferAtHook(operation) && reach.Time > .80f &&
            HookPalmAt(hand, contact.WorldPalm, HookGateTolerance) ? hook : null;
    }

    private void AdvanceHookArrival(KeeperHand hand, HookReach reach, KeeperHandContact contact, float delta)
    {
        bool carrying = Hands.GetHeld(hand) != null;
        float duration = reach.Operation switch
        {
            HookOperation.Hang => HookHangSeconds,
            HookOperation.Exchange => HookExchangeSeconds,
            _ => HookTakeSeconds
        };
        reach.Time = Mathf.MoveToward(reach.Time, 1, delta / duration);
        var goal = HookFrame.AffineInverse() * contact.WorldPalm;
        float side = HookSide(hand);
        var departure = new Vector3(side * .046f, .075f, -.085f);
        var entry = new Vector3(side * .046f, carrying ? .062f : -.018f, -.103f);
        reach.Current = KeeperEquipmentPath.Approach(reach.Start, goal, departure, entry, reach.Time, side * .23f);
        (reach.Grip, reach.Radius) = (contact.Grip, contact.Radius);
        reach.Shape = carrying ? 1 : Mathf.Lerp(reach.StartingShape, 1, Mathf.SmoothStep(.49f, 1, reach.Time));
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
        if (reach.Operation == HookOperation.Exchange)
        {
            var mount = Hands.HookMount(hook);
            var fit = mount.GetGlobalTransformInterpolated().AffineInverse() * Hands.OnHook(hook).GetGlobalTransformInterpolated();
            Hands.TransferAtHook(hand, hook);
            Hands.HoldHookPickup(hand, mount, fit);
            StartHookPhase(hand, reach, HookPhase.Regrasping);
            return;
        }
        reach.Lifting = reach.Operation == HookOperation.Take;
        Hands.TransferAtHook(hand, hook);
        WithdrawHookHand(hand);
    }

    private void ReleaseHookButton(KeeperHand hand)
    {
        ReachOf(hand).Pressed = false;
        WithdrawHookHand(hand);
    }

    private void WithdrawHookHand(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        if (reach.Phase != HookPhase.Reaching) return;
        StartHookPhase(hand, reach, HookPhase.Withdrawing);
    }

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
        float lift = reach.Lifting ? .064f : .028f * reach.StartingEffort;
        float clearance = Mathf.Lerp(.025f, .094f, reach.StartingEffort);
        reach.Current = KeeperEquipmentPath.Clear(reach.Start, HookSide(hand), reach.Time, lift, clearance);
        reach.Weight = KeeperEquipmentPath.ReturnWeight(reach.Time);
        var item = Hands.GetHeld(hand);
        if (item != null) (reach.Grip, reach.Radius, reach.Shape) = (item.Profile.Grip, item.Profile.GripRadius, 1);
        else reach.Shape = reach.StartingShape * (1 - Mathf.SmoothStep(0, .68f, reach.Time));
        if (reach.Time == 1) reach.Phase = HookPhase.Idle;
        return reach.Lifting && reach.Time < .52f ? reach.Target : null;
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
        (reach.Grip, reach.Radius) = (contact.Grip, contact.Radius);
        reach.Shape = .24f + .76f * Mathf.SmoothStep(.45f, 1, reach.Time);
        if (reach.Time < 1 || !HookPalmAt(hand, contact.WorldPalm, HookRegraspTolerance)) return;
        Hands.SeatHookPickup(hand);
        reach.Lifting = true;
        StartHookPhase(hand, reach, HookPhase.Withdrawing);
    }

    private void ResetHookHand(KeeperHand hand)
    {
        Hands.SeatHookPickup(hand, moving: true);
        var reach = ReachOf(hand);
        (reach.Pressed, reach.Phase) = (false, HookPhase.Idle);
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

    private void PresentHookView(float delta, ref Vector3 eye, ref Vector3 aim)
    {
        if (InspectingHooks && !CanInspectHooks) CloseChestHooks();
        _hookView = Mathf.MoveToward(_hookView, InspectingHooks ? 1 : 0, delta / HookLookSeconds);
        if (_hookView == 0) return;
        float t = Mathf.SmoothStep(0, 1, _hookView);
        var forward = Basis.FromEuler(new(0, LookYaw, 0)) * Vector3.Forward;
        eye += forward * (.22f*t);
        var toHook = HookFrame.Origin - eye;
        float pitch = Mathf.Atan2(toHook.Y, toHook.Dot(forward));
        aim.X = Mathf.Lerp(aim.X, pitch + .09f, t);
    }

    private static readonly string[] HookNames = ["左", "中左", "中右", "右"];

    private void UpdateHookHint()
    {
        var summary = new System.Text.StringBuilder();
        foreach (var hook in ChestHooks.All)
        {
            if (summary.Length > 0) summary.Append("　　 ");
            summary.Append(HookNames[(int)hook]).Append(" · ").Append(Hands.OnHook(hook)?.DisplayLabel ?? "空");
        }
        string text = summary.ToString();
        if (_hookHand is { } hand)
            text += "\n" + (hand == KeeperHand.Left ? "左手 · " : "右手 · ") + HookPrompt(hand, ReachOf(hand));
        else if (ShowButtonHints) text += "\n长按左键或右键伸手";
        if (_hookHint.Text != text) _hookHint.Text = text;
    }

    private string HookPrompt(KeeperHand hand, HookReach reach)
    {
        if (reach.Phase == HookPhase.Regrasping) return "正在取下装备";
        if (reach.Phase != HookPhase.Reaching || reach.Target is not { } hook)
            return ShowButtonHints ? "左右移动选择挂钩" : "选择挂钩";
        string prefix = HookReady(hand, reach) ? (ShowButtonHints ? "松键" : "") : "准备";
        string held = Hands.GetHeld(hand)?.DisplayLabel, hung = Hands.OnHook(hook)?.DisplayLabel;
        return Hands.Operation(hand, hook) switch
        {
            HookOperation.Take => prefix + "取下" + hung,
            HookOperation.Hang => prefix + "挂上" + held,
            HookOperation.Exchange => $"{prefix}挂上{held}，取下{hung}",
            HookOperation.Empty => "空钩",
            HookOperation.NoFit => "装备与挂点或手位不匹配",
            _ => "等待手部就位"
        };
    }
}
