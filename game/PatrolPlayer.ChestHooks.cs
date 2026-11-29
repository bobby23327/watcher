using Godot;

public partial class PatrolPlayer
{
    private const string InspectHooks = "keeper_inspect_hooks";
    private const float HookReachSeconds = .30f, HookLookSeconds = .34f, HookContactTolerance = .038f;
    private const float SelectionHysteresis = .055f;
    private sealed class HookReach
    {
        public ChestHook? Target;
        public Transform3D Start, Current;
        public float Time;
    }

    private readonly HookReach[] _reaches = new HookReach[2];
    private KeeperHand? _hookHand;
    private float _hookCursorX, _hookView;
    private Label _hookHint;
    internal bool InspectingHooks { get; private set; }
    internal event System.Action ChestHookModeChanged;
    private bool CanInspectHooks => HasControlInput && !Piloting && !_climb.Active &&
        CurrentMedium == Medium.Land && (_interaction?.AllowsHandInput ?? true);
    private Transform3D HookFrame => Hands.HookMount(ChestHook.Middle).GetGlobalTransformInterpolated();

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
        if (input is InputEventMouseMotion move) _hookCursorX = move.Position.X;
        if (input is InputEventMouseButton button && button.ButtonIndex is MouseButton.Left or MouseButton.Right)
        {
            _hookCursorX = button.Position.X;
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
        System.Array.Clear(_reaches);
        Hands.AnimateGates(null, 1);
        _handInput.Reconcile();
        ChestHookModeChanged?.Invoke();
    }

    private void BeginHookReach(KeeperHand hand)
    {
        int i = KeeperHands.Slot(hand);
        if (_reaches[i] != null) return;
        _reaches[i] = new() { Current = HookFrame.AffineInverse() * Hands.PalmTransform(hand) };
        _hookHand = hand;
        AimHookReach(_reaches[i], SelectedHook());
    }

    private void EndHookReach(KeeperHand hand)
    {
        int i = KeeperHands.Slot(hand);
        if (_reaches[i] is not { } reach) return;
        var selected = _hookHand == hand ? SelectedHook() : null;
        _reaches[i] = null;
        if (_hookHand != hand) return;
        if (selected is { } hook && reach.Target == hook && HookReady(hand, reach))
            Hands.TransferAtHook(hand, hook);
        var other = hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
        var remaining = _reaches[KeeperHands.Slot(other)];
        _hookHand = remaining == null ? null : other;
        if (remaining != null) AimHookReach(remaining, selected);
        UpdateHookHint();
    }

    private ChestHook? SelectedHook()
    {
        if (_hookView < .85f) return null;
        float X(ChestHook hook) => Lens.UnprojectPosition(Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin).X;
        float left = X(ChestHook.Left), mid = X(ChestHook.Middle), right = X(ChestHook.Right);
        if (_hookCursorX < left - (mid-left)*.55f || _hookCursorX > right + (right-mid)*.55f) return null;
        float a = (left+mid)*.5f, b = (right+mid)*.5f;
        float margin = SelectionHysteresis * Mathf.Min(mid-left, right-mid);
        var previous = _hookHand is { } hand ? _reaches[KeeperHands.Slot(hand)]?.Target : null;
        if (previous == ChestHook.Left && _hookCursorX < a+margin) return ChestHook.Left;
        if (previous == ChestHook.Right && _hookCursorX > b-margin) return ChestHook.Right;
        if (previous == ChestHook.Middle && _hookCursorX >= a-margin && _hookCursorX <= b+margin) return ChestHook.Middle;
        return _hookCursorX < a ? ChestHook.Left : _hookCursorX > b ? ChestHook.Right : ChestHook.Middle;
    }

    private static void AimHookReach(HookReach reach, ChestHook? target)
    {
        reach.Start = reach.Current;
        reach.Target = target;
        reach.Time = 0;
    }

    private void AdvanceHookReach(float delta)
    {
        ChestHook? opened = null;
        if (_hookHand is { } hand)
        {
            var reach = _reaches[KeeperHands.Slot(hand)];
            var selected = SelectedHook();
            if (reach.Target != selected) AimHookReach(reach, selected);
            if (selected is { } hook)
            {
                var goal = HookFrame.AffineInverse() * Hands.HookContact(hand, hook).WorldPalm;
                reach.Time = Mathf.Min(1, reach.Time + delta / HookReachSeconds);
                float t = Mathf.SmoothStep(0, 1, reach.Time);
                reach.Current = reach.Start.InterpolateWith(goal, t);
                reach.Current.Origin += Vector3.Forward * (.045f * 4*t*(1-t));
                if (HookReady(hand, reach)) opened = hook;
            }
        }
        Hands.AnimateGates(opened, delta);
        UpdateHookHint();
    }

    private bool HookReady(KeeperHand hand, HookReach reach)
    {
        if (reach.Target is not { } hook || reach.Time < 1 || !CanInspectHooks) return false;
        if (Hands.Operation(hand, hook) is not (HookOperation.Take or HookOperation.Hang or HookOperation.Exchange)) return false;
        return Hands.PalmTransform(hand).Origin.DistanceTo(Hands.HookContact(hand, hook).WorldPalm.Origin) <= HookContactTolerance;
    }

    internal KeeperHandContact? InspectHand(KeeperHand hand)
    {
        var reach = _reaches[KeeperHands.Slot(hand)];
        if (reach == null) return null;
        var item = Hands.GetHeld(hand);
        return new(HookFrame * reach.Current, item?.Profile.Grip ?? KeeperGrip.Pinch, item?.Profile.GripRadius ?? .012f, 0);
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

    private void UpdateHookHint()
    {
        string Contents(ChestHook hook) => Hands.OnHook(hook)?.DisplayLabel ?? "空";
        var summary = $"左 · {Contents(ChestHook.Left)}　　 中 · {Contents(ChestHook.Middle)}　　 右 · {Contents(ChestHook.Right)}";
        string text = summary;
        if (_hookHand is { } hand && _reaches[KeeperHands.Slot(hand)] is { } reach)
            text += "\n" + (hand == KeeperHand.Left ? "左手 · " : "右手 · ") + HookPrompt(hand, reach);
        else if (ShowButtonHints) text += "\n长按左键或右键伸手";
        if (_hookHint.Text != text) _hookHint.Text = text;
    }

    private string HookPrompt(KeeperHand hand, HookReach reach)
    {
        if (reach.Target is not { } hook) return ShowButtonHints ? "左右移动选择挂钩" : "选择挂钩";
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
