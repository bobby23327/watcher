using Godot;
using System;
using System.Collections.Generic;

internal sealed class KeeperHandInput
{
    private enum Command { Swap, StowLeft, StowRight, UseLeft, UseRight }
    private static readonly StringName[] Actions =
        ["keeper_swap", "keeper_stow_left", "keeper_stow_right", "keeper_use_left", "keeper_use_right"];

    // A trigger reports many motion events per squeeze. A release from another device
    // must not end a held radio press or retrigger a swap.
    private readonly record struct Source(Command Command, int Device, InputEventType Type);
    private enum InputEventType { Keyboard, Mouse, Button, Axis, Action }
    private readonly HashSet<Source> _pressed = [];
    private readonly int[] _counts = new int[Actions.Length];

    internal bool Receive(InputEvent input, bool enabled, PatrolPlayer player)
    {
        InputEventType? type = input switch
        {
            InputEventKey => InputEventType.Keyboard, InputEventMouseButton => InputEventType.Mouse,
            InputEventJoypadButton => InputEventType.Button, InputEventJoypadMotion => InputEventType.Axis,
            InputEventAction => InputEventType.Action, _ => null
        };
        if (type == null || input.IsEcho()) return false;
        for (int i = 0; i < Actions.Length; i++)
        {
            if (!input.IsAction(Actions[i])) continue;
            var source = new Source((Command)i, input.Device, type.Value);
            bool down = ControlBinding.IsHeld(input, Actions[i]);
            if (ControlBinding.TryReadEvent(input, out var binding) && binding.IsWheel)
            {
                if (down && enabled) Apply(player, source.Command, true);
            }
            else UpdatePress(player, source, down, enabled);
            return enabled;
        }
        return false;
    }

    private void UpdatePress(PatrolPlayer player, Source source, bool down, bool enabled)
    {
        int index = (int)source.Command;
        if (down && _pressed.Add(source))
        {
            if (++_counts[index] == 1 && enabled) Apply(player, source.Command, true);
        }
        else if (!down && _pressed.Remove(source) && --_counts[index] == 0)
            Apply(player, source.Command, false);
    }

    internal void Cancel(PatrolPlayer player)
    {
        Apply(player, Command.UseLeft, false);
        Apply(player, Command.UseRight, false);
    }

    internal void Reconcile()
    {
        // Focus loss can clear the OS input state without delivering a matching release.
        for (int i = 0; i < Actions.Length; i++)
        {
            if (_counts[i] == 0 || Input.IsActionPressed(Actions[i])) continue;
            var command = (Command)i;
            _pressed.RemoveWhere(source => source.Command == command);
            _counts[i] = 0;
        }
    }

    private static void Apply(PatrolPlayer player, Command command, bool pressed)
    {
        var hands = player.Hands;
        switch (command)
        {
            case Command.Swap: if (pressed) hands.SwapHands(); break;
            case Command.StowLeft: if (pressed) hands.ToggleStowed(KeeperHand.Left); break;
            case Command.StowRight: if (pressed) hands.ToggleStowed(KeeperHand.Right); break;
            case Command.UseLeft:
            case Command.UseRight:
                var hand = command == Command.UseLeft ? KeeperHand.Left : KeeperHand.Right;
                bool handled = player.HandleBoatHookUse(hand, pressed) || player.HandleHelmUse(hand, pressed);
                if (!handled || !pressed) hands.SetUsing(hand, pressed);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(command));
        }
    }
}
