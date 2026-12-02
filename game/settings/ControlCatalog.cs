using Godot;
using System;
using System.Collections.Generic;

internal enum ControlCommand
{
    Forward, Back, Left, Right, Fast, Crouch, Climb, Rise, Dive, Interact, Equipment,
    InspectHooks, SwapHands, StowLeft, StowRight, UseLeft, UseRight,
    Anchor, Tie, HelmPanel, HelmPress, FilterNext, FilterPrevious,
}

[Flags]
internal enum ControlContext
{
    Land = 1 << 0, Water = 1 << 1, Deck = 1 << 2, Driving = 1 << 3,
    Hooks = 1 << 4, HelmPanel = 1 << 5, Telescope = 1 << 6,
    OnFoot = Land | Deck,
    Mobility = OnFoot | Water | Driving | Hooks | HelmPanel | Telescope,
    Gear = OnFoot | Driving | Telescope,
}

internal enum BindingBehavior { Hold, Tap }

internal sealed record ControlAction(ControlCommand Command, StringName KeyboardAction, StringName PadAction,
    ControlContext Context, ControlBinding DefaultKeyboard, ControlBinding DefaultPad, BindingBehavior Behavior)
{
    internal StringName Name(BindingDevice device) => device == BindingDevice.Gamepad ? PadAction : KeyboardAction;
    internal ControlBinding Default(BindingDevice device) => device == BindingDevice.Gamepad ? DefaultPad : DefaultKeyboard;
    internal bool HasFixedPadDirection => Command is ControlCommand.Forward or ControlCommand.Back or ControlCommand.Left or ControlCommand.Right;
    internal bool AllowsUnassigned(BindingDevice device) => HasFixedPadDirection && device == BindingDevice.Gamepad;
}

internal readonly record struct BindingSlot(ControlAction Action, BindingDevice Device)
{
    internal string ConfigKey => $"{(Device == BindingDevice.Gamepad ? "pad" : "keyboard")}_{Action.KeyboardAction}";
    internal ControlBinding Default => Action.Default(Device);

    internal bool CanUse(ControlBinding binding) => binding.Assigned
        ? binding.Device == Device && !ControlCatalog.IsReserved(binding) && (!binding.IsWheel || Action.Behavior == BindingBehavior.Tap)
        : Action.AllowsUnassigned(Device);
}

internal static class ControlCatalog
{
    internal const string HelmPanel = "voyage_panel";
    internal const string HelmPress = "voyage_panel_press";
    internal const string FilterNext = "telescope_filter_next";
    internal const string FilterPrevious = "telescope_filter_previous";
    internal const string UseLeft = "keeper_use_left";
    internal const string UseRight = "keeper_use_right";
    internal const string Interact = "patrol_interact";
    internal static readonly BindingDevice[] Devices = Enum.GetValues<BindingDevice>();

    private const ControlContext Traversal = ControlContext.OnFoot | ControlContext.Water | ControlContext.Telescope;
    private const ControlContext Working = ControlContext.Gear | ControlContext.Water;
    internal static readonly ControlAction[] Actions =
    [
        Direction(ControlCommand.Forward, "survey_forward", "patrol_pad_digital_forward", Key.W),
        Direction(ControlCommand.Back, "survey_back", "patrol_pad_digital_back", Key.S),
        Direction(ControlCommand.Left, "survey_left", "patrol_pad_digital_left", Key.A),
        Direction(ControlCommand.Right, "survey_right", "patrol_pad_digital_right", Key.D),
        Split(ControlCommand.Fast, "survey_fast", "patrol_pad_sprint", Traversal, Key.Shift, JoyButton.LeftStick),
        Shared(ControlCommand.Crouch, "patrol_crouch", ControlContext.OnFoot | ControlContext.Hooks | ControlContext.Telescope, Key.Ctrl, JoyButton.B),
        Shared(ControlCommand.Climb, "patrol_climb", ControlContext.OnFoot | ControlContext.Hooks | ControlContext.Telescope, Key.F, JoyButton.Y, BindingBehavior.Tap),
        Split(ControlCommand.Rise, "survey_rise", "patrol_pad_rise", Traversal | ControlContext.Hooks, Key.Space, JoyButton.A),
        Split(ControlCommand.Dive, "survey_descend", "patrol_pad_dive", ControlContext.Water, Key.Q, JoyButton.B),
        Shared(ControlCommand.Interact, Interact, Working, Key.E, JoyButton.X),
        Shared(ControlCommand.Equipment, "voyage_beacon", ControlContext.Gear, Key.B, JoyButton.LeftShoulder),
        Shared(ControlCommand.InspectHooks, "keeper_inspect_hooks", ControlContext.OnFoot | ControlContext.Hooks | ControlContext.Telescope, Key.Alt, JoyButton.Back),
        Shared(ControlCommand.SwapHands, "keeper_swap", Working, Key.X, JoyButton.DpadUp, BindingBehavior.Tap),
        Shared(ControlCommand.StowLeft, "keeper_stow_left", Working, Key.Key1, JoyButton.DpadLeft, BindingBehavior.Tap),
        Shared(ControlCommand.StowRight, "keeper_stow_right", Working, Key.Key2, JoyButton.DpadRight, BindingBehavior.Tap),
        MouseAction(ControlCommand.UseLeft, UseLeft, Working | ControlContext.Hooks, MouseButton.Left, ControlBinding.Trigger(JoyAxis.TriggerLeft)),
        MouseAction(ControlCommand.UseRight, UseRight, Working | ControlContext.Hooks, MouseButton.Right, ControlBinding.Trigger(JoyAxis.TriggerRight)),
        Shared(ControlCommand.Anchor, "voyage_anchor", ControlContext.Deck | ControlContext.Driving | ControlContext.Telescope, Key.R, JoyButton.Y, BindingBehavior.Tap),
        Shared(ControlCommand.Tie, "voyage_tie", ControlContext.Deck | ControlContext.Driving | ControlContext.Telescope, Key.T, JoyButton.RightShoulder, BindingBehavior.Tap),
        Shared(ControlCommand.HelmPanel, HelmPanel, ControlContext.Driving | ControlContext.HelmPanel, Key.Space, JoyButton.LeftStick),
        MouseAction(ControlCommand.HelmPress, HelmPress, ControlContext.HelmPanel, MouseButton.Left, ControlBinding.Button(JoyButton.A)),
        MouseAction(ControlCommand.FilterNext, FilterNext, ControlContext.Telescope, MouseButton.WheelUp, ControlBinding.Button(JoyButton.DpadUp), BindingBehavior.Tap),
        MouseAction(ControlCommand.FilterPrevious, FilterPrevious, ControlContext.Telescope, MouseButton.WheelDown, ControlBinding.Button(JoyButton.DpadDown), BindingBehavior.Tap),
    ];

    internal static bool IsReserved(ControlBinding binding) =>
        binding.Kind == ControlBindingKind.Key && (Key)binding.Code is Key.Escape or Key.Tab or Key.Enter or Key.KpEnter
        || binding.Kind == ControlBindingKind.Button && (JoyButton)binding.Code is JoyButton.Start or JoyButton.Guide;

    internal static IEnumerable<BindingSlot> Slots()
    {
        foreach (var action in Actions)
            foreach (var device in Devices)
                yield return new(action, device);
    }

    internal static bool CanShare(BindingSlot a, BindingSlot b, ControlBinding binding)
    {
        if (a.Device != b.Device || (a.Action.Context & b.Action.Context) == 0) return true;
        // The original Y and D-pad-up shortcuts use target priority or the active optical view.
        if (binding != a.Default || binding != b.Default) return false;
        return (a.Action.Command, b.Action.Command) is
            (ControlCommand.Climb, ControlCommand.Anchor) or (ControlCommand.Anchor, ControlCommand.Climb) or
            (ControlCommand.SwapHands, ControlCommand.FilterNext) or (ControlCommand.FilterNext, ControlCommand.SwapHands);
    }

    internal static bool IsRuntimeAction(ControlAction definition, StringName action) =>
        action == HelmPress || action == FilterNext || action == FilterPrevious ||
        definition.HasFixedPadDirection && action == definition.PadAction;

    private static ControlAction Direction(ControlCommand command, string keyboard, string pad, Key key) =>
        new(command, keyboard, pad, ControlContext.Mobility, ControlBinding.Keyboard(key), default, BindingBehavior.Hold);

    private static ControlAction Split(ControlCommand command, string keyboard, string pad, ControlContext context,
        Key key, JoyButton button) =>
        new(command, keyboard, pad, context, ControlBinding.Keyboard(key), ControlBinding.Button(button), BindingBehavior.Hold);

    private static ControlAction Shared(ControlCommand command, string action, ControlContext context, Key key,
        JoyButton button, BindingBehavior behavior = BindingBehavior.Hold) =>
        new(command, action, action, context, ControlBinding.Keyboard(key), ControlBinding.Button(button), behavior);

    private static ControlAction MouseAction(ControlCommand command, string action, ControlContext context, MouseButton mouse,
        ControlBinding pad, BindingBehavior behavior = BindingBehavior.Hold) =>
        new(command, action, action, context, ControlBinding.Mouse(mouse), pad, behavior);
}
