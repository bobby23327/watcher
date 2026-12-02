using Godot;
using System;

public partial class PatrolPlayer
{
    private ControlSource _hookOpener;
    private const float SelectionHysteresis = .055f, HookOuterReach = .55f;
    // The right stick picks hooks by direction; it must lean past StickEngage and stay sticky after it recentres.
    private const float StickEngage = .55f, StickHysteresis = .12f;
    // Resting sticks drift; only a deliberate deflection marks the gamepad as the active device for prompts.
    private const float PadActivity = .3f;
    private enum HookSelector { Pointer, Stick }
    private HookSelector _hookSelector;
    private ChestHook? _pointedHook;
    private bool _hookPointerMoved;
    private float _hookCursorX;
    private Vector2 _hookStick;

    private bool ReceiveHookInput(InputEvent input, bool enabled)
    {
        if (input.IsAction(InspectHooks))
            return ReceiveHookOpener(input, enabled);
        if (!InspectingHooks) return false;
        _handInput.Receive(input, false, this);
        _interaction?.Receive(input, false);
        if (input is InputEventMouseMotion move) MoveHookPointer(move.Position.X);
        else if (input is InputEventJoypadMotion { Axis: JoyAxis.RightX or JoyAxis.RightY } stick)
            ReceiveHookStick(stick);
        else ReceiveHookHand(input, enabled);
        return true;
    }

    private bool ReceiveHookOpener(InputEvent input, bool enabled)
    {
        if (input.IsEcho()) return InspectingHooks;
        if (!InspectingHooks && !(enabled && CanInspectHooks)) return false;
        bool held = ControlBinding.IsHeld(input, InspectHooks);
        var source = ControlSource.From(input);
        if (!held && InspectingHooks && source == _hookOpener) CloseChestHooks();
        else if (held && !InspectingHooks)
        {
            _hookOpener = source;
            OpenChestHooks(source.IsPad);
        }
        return true;
    }

    private void ReceiveHookHand(InputEvent input, bool enabled)
    {
        if (input.IsEcho()) return;
        bool pad = ControlSource.From(input).IsPad;
        if (input.IsPressed() || ControlBinding.IsDigitalPress(input)) _hookPadInput = pad;
        if (input is InputEventMouseButton mouse) MoveHookPointer(mouse.Position.X);
        var source = pad ? HookUseSource.Pad : HookUseSource.Pointer;
        if (input.IsAction(ControlCatalog.UseLeft)) UpdateHookHand(input, ControlCatalog.UseLeft, KeeperHand.Left, source, enabled);
        else if (input.IsAction(ControlCatalog.UseRight)) UpdateHookHand(input, ControlCatalog.UseRight, KeeperHand.Right, source, enabled);
    }

    private void UpdateHookHand(InputEvent input, StringName action, KeeperHand hand, HookUseSource source, bool enabled)
    {
        bool held = ControlBinding.IsHeld(input, action);
        if (enabled || !held) UseHookHand(hand, source, held);
    }

    private void ReceiveHookStick(InputEventJoypadMotion stick)
    {
        if (Mathf.Abs(stick.AxisValue) > PadActivity) _hookPadInput = true;
        if (stick.Axis == JoyAxis.RightX) _hookStick.X = stick.AxisValue;
        else _hookStick.Y = stick.AxisValue;
        SteerHookStick();
    }

    // Triggers repeat motion events while squeezed; only edges of each source count as presses.
    private void UseHookHand(KeeperHand hand, HookUseSource source, bool pressed)
    {
        var reach = ReachOf(hand);
        if (pressed == reach.Sources.HasFlag(source)) return;
        bool wasPressed = reach.Pressed;
        reach.Sources = pressed ? reach.Sources | source : reach.Sources & ~source;
        if (_hookControlMode == ChestHookControlMode.PointAndClick)
        {
            if (pressed) ClickHookHand(hand);
            return;
        }
        if (pressed && !wasPressed) BeginHookReach(hand);
        else if (!pressed && !reach.Pressed) EndHookReach(hand);
    }

    private void BeginHookReach(KeeperHand hand)
    {
        if (_hookHand is { } previous && previous != hand) WithdrawHookHand(previous);
        _hookHand = hand;
    }

    private void EndHookReach(KeeperHand hand)
    {
        if (_hookHand != hand) return;
        var reach = ReachOf(hand);
        if (SelectedHook() is { } hook && reach.Target == hook && HookReady(hand, reach)) CompleteHookReach(hand, hook);
        else WithdrawHookHand(hand);
        var other = OtherHand(hand);
        _hookHand = ReachOf(other).Pressed ? other : null;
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
        _hookCursorX = center.X;
        _pointedHook = null;
        _hookPointerMoved = true;
        _hookSelector = HookSelector.Pointer;
        _hookStick = Vector2.Zero;
        GetViewport().WarpMouse(center);
    }

    private void MoveHookPointer(float x)
    {
        if (Mathf.IsEqualApprox(x, _hookCursorX)) return;
        _hookCursorX = x;
        _hookPointerMoved = true;
        _hookSelector = HookSelector.Pointer;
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
        if (_hookCursorX < x[0] - first * HookOuterReach || _hookCursorX > x[^1] + last * HookOuterReach) return null;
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
        return _hookCursorX >= low - margin && _hookCursorX <= high + margin;
    }
}
