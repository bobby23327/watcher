using Godot;
using System;

public partial class PatrolPlayer
{
    private const float SelectionHysteresis = .055f, HookOuterReach = .55f;
    // The right stick picks hooks by direction; it must lean past StickEngage and stay sticky after it recentres.
    private const float StickEngage = .55f, StickHysteresis = .12f;

    private enum HookSelector { Pointer, Stick }
    private HookSelector _hookSelector;
    private ChestHook? _pointedHook;
    private bool _hookPointerMoved;
    private Vector2 _hookCursor;
    private Vector2 _hookStick;

    private void ReceiveHookSelection(InputEvent input)
    {
        _hookPadInput = ControlPrompt.Observe(input, HookDevice) == BindingDevice.Gamepad;
        switch (input)
        {
            case InputEventMouseMotion move: MoveHookPointer(move.Position); break;
            case InputEventMouseButton button when input.IsAction(ControlCatalog.UseLeft) || input.IsAction(ControlCatalog.UseRight):
                MoveHookPointer(button.Position);
                break;
            case InputEventJoypadMotion { Axis: JoyAxis.RightX or JoyAxis.RightY } stick:
                if (stick.Axis == JoyAxis.RightX) _hookStick.X = stick.AxisValue;
                else _hookStick.Y = stick.AxisValue;
                SteerHookStick();
                PresentHookCursor();
                break;
        }
    }

    internal void BeginHookUse(KeeperHand hand)
    {
        if (_hookControlMode == ChestHookControlMode.PointAndClick) { ClickHookHand(hand); return; }
        if (_hookHand is { } previous && previous != hand) WithdrawHookHand(previous);
        _hookHand = hand;
        PresentHookCursor();
    }

    internal void ReleaseHookUse(KeeperHand hand)
    {
        if (_hookControlMode != ChestHookControlMode.HoldToSelect || _hookHand != hand) return;
        var reach = ReachOf(hand);
        if (SelectedHook() is { } hook && reach.Target == hook && HookReady(hand, reach)) CompleteHookReach(hand, hook);
        else WithdrawHookHand(hand);
        var other = OtherHand(hand);
        var (pointer, gamepad) = _handInput.HookUseSources(other);
        _hookHand = pointer || gamepad ? other : null;
        UpdateHookPrompts();
    }

    private void ClickHookHand(KeeperHand hand)
    {
        var reach = ReachOf(hand);
        if (reach.Latch != null)
        {
            WithdrawHookHand(hand);
            return;
        }
        if (HookHandRecovering(reach) || SelectedHook() is not { } hook || !CanTransferAtHook(Hands.Operation(hand, hook))) return;
        if (_hookHand is { } previous && previous != hand) WithdrawHookHand(previous);
        reach.Latch = hook;
        _hookHand = hand;
        UpdateHookPrompts();
    }

    private static KeeperHand OtherHand(KeeperHand hand) => hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;

    private HookReach ReachOf(KeeperHand hand) => _reaches[KeeperHands.Slot(hand)];

    private void ResetHookPointer()
    {
        var center = GetViewport().GetVisibleRect().GetCenter();
        _hookCursor = center;
        _pointedHook = null;
        _hookPointerMoved = true;
        _hookSelector = HookSelector.Pointer;
        _hookStick = Vector2.Zero;
        GetViewport().WarpMouse(center);
    }

    private void MoveHookPointer(Vector2 position)
    {
        if (position == _hookCursor && _hookSelector == HookSelector.Pointer) return;
        if (!Mathf.IsEqualApprox(position.X, _hookCursor.X)) _hookPointerMoved = true;
        _hookCursor = position;
        _hookSelector = HookSelector.Pointer;
        PresentHookCursor();
    }

    private void SteerHookStick()
    {
        float lean = _hookStick.Length();
        if (lean < StickEngage) return;
        _hookSelector = HookSelector.Stick;
        _hookPointerMoved = false;
        // Sine of the lean from vertical splits the stick into one sector per hook, left to right.
        float across = _hookStick.X / lean;
        if (_pointedHook is { } held && InStickSector(across, (int)held, StickHysteresis)) return;
        for (int i = 0; i < ChestHooks.Count; i++)
            if (InStickSector(across, i, 0)) _pointedHook = ChestHooks.All[i];
    }

    private static bool InStickSector(float across, int index, float hysteresis)
    {
        float width = 2f / ChestHooks.Count;
        float low = index == 0 ? float.NegativeInfinity : -1 + index * width;
        float high = index == ChestHooks.Count - 1 ? float.PositiveInfinity : -1 + (index + 1) * width;
        return across >= low - hysteresis && across < high + hysteresis;
    }

    private ChestHook? SelectedHook()
    {
        if (_hookView < HookSelectableView) return null;
        if (_hookSelector == HookSelector.Stick || !_hookPointerMoved) return _pointedHook;
        _hookPointerMoved = false;
        return _pointedHook = ProjectHookPointer();
    }

    private ChestHook? ProjectHookPointer()
    {
        var hooks = ChestHooks.All;
        Span<float> x = stackalloc float[hooks.Length];
        for (int i = 0; i < hooks.Length; i++) x[i] = HookScreenPoint(hooks[i]).X;
        float last = x[^1] - x[^2], first = x[1] - x[0];
        if (_hookCursor.X < x[0] - first * HookOuterReach || _hookCursor.X > x[^1] + last * HookOuterReach) return null;
        if (ActiveHookTarget() is { } held && InHookCell(x, (int)held, SelectionHysteresis)) return held;
        for (int i = 0; i < hooks.Length; i++)
            if (InHookCell(x, i, 0)) return hooks[i];
        return null;
    }

    private Vector2 HookScreenPoint(ChestHook hook) =>
        Lens.UnprojectPosition(Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin);

    // Cells split at midpoints between neighbouring hooks; outer cells are bounded by the reach test above.
    private bool InHookCell(ReadOnlySpan<float> x, int index, float hysteresis)
    {
        float low = index == 0 ? float.NegativeInfinity : (x[index - 1] + x[index]) * .5f;
        float high = index == x.Length - 1 ? float.PositiveInfinity : (x[index] + x[index + 1]) * .5f;
        float spacing = index == 0 ? x[1] - x[0] : x[index] - x[index - 1];
        float margin = hysteresis * spacing;
        return _hookCursor.X >= low - margin && _hookCursor.X <= high + margin;
    }
}
