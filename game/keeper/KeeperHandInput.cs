using Godot;
using System;
using System.Collections.Generic;

internal sealed class KeeperHandInput
{
    internal enum Route { Disabled, Equipment, Hooks, HelmPanel }
    private enum Command { Inspect, Swap, StowLeft, StowRight, UseLeft, UseRight }
    private enum Owner { None, HookInspection, HelmInspection, Equipment, HookReach }
    private enum InputKind { PhysicalKey, Key, Mouse, Button, Axis, Action }
    private const double SalvageDropSeconds = .5d;
    private static readonly StringName[] Actions =
        [ControlCatalog.Inspect, "keeper_swap", "keeper_stow_left", "keeper_stow_right", ControlCatalog.UseLeft, ControlCatalog.UseRight];

    private readonly record struct Source(Command Command, InputKind Kind, int Device, long Code = 0, KeyLocation Location = default)
    {
        internal bool FromGamepad => Kind is InputKind.Axis or InputKind.Button;

        internal bool StillPressed => Kind switch
        {
            InputKind.PhysicalKey => Input.IsPhysicalKeyPressed((Key)Code),
            InputKind.Key => Input.IsKeyPressed((Key)Code),
            InputKind.Mouse => Input.IsMouseButtonPressed((MouseButton)Code),
            InputKind.Button => Input.IsJoyButtonPressed(Device, (JoyButton)Code),
            InputKind.Axis => Input.GetJoyAxis(Device, (JoyAxis)Code) >= ControlBinding.TriggerPress,
            InputKind.Action => Input.IsActionPressed(Actions[(int)Command]),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };

        internal static Source? From(InputEvent input, Command command) => input switch
        {
            InputEventKey { PhysicalKeycode: not Key.None } key =>
                new(command, InputKind.PhysicalKey, key.Device, (long)key.PhysicalKeycode, key.Location),
            InputEventKey { Keycode: not Key.None } key =>
                new(command, InputKind.Key, key.Device, (long)key.Keycode, key.Location),
            InputEventMouseButton button => new(command, InputKind.Mouse, button.Device, (long)button.ButtonIndex),
            InputEventJoypadButton button => new(command, InputKind.Button, button.Device, (long)button.ButtonIndex),
            InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } motion =>
                new(command, InputKind.Axis, motion.Device, (long)motion.Axis),
            InputEventAction action => new(command, InputKind.Action, action.Device),
            _ => null,
        };
    }

    private sealed class Press(Owner owner)
    {
        internal Owner Owner = owner;
        internal HandheldItem Salvage;
        internal uint Placement;
        internal double HeldSeconds;
    }

    private readonly Dictionary<Source, Press> _down = new();

    internal bool Receive(InputEvent input, Route route, PatrolPlayer player)
    {
        for (int i = 0; i < Actions.Length; i++)
        {
            var action = Actions[i];
            if (!input.IsAction(action) || Source.From(input, (Command)i) is not { } source) continue;
            var owner = SelectOwner(source.Command, route, player);
            if (!input.IsEcho()) ReceiveSource(input, action, source, owner, route, player);
            return owner != Owner.None;
        }
        return false;
    }

    private void ReceiveSource(InputEvent input, StringName action, Source source, Owner owner, Route route, PatrolPlayer player)
    {
        if (!ControlBinding.IsHeld(input, action))
        {
            ReleaseFrom(source, route, player);
            return;
        }
        PressFrom(source, owner, player);
        // Wheel steps have no physical hold for the source owner to wait on.
        if (ControlBinding.TryReadEvent(input, out var binding) && binding.IsWheel)
            ReleaseFrom(source, route, player);
    }

    private static Owner SelectOwner(Command command, Route route, PatrolPlayer player)
    {
        if (route == Route.Disabled) return Owner.None;
        if (command == Command.Inspect)
        {
            if (player.Piloting) return Owner.HelmInspection;
            return player.CanInspectHooks ? Owner.HookInspection : Owner.None;
        }
        return route switch
        {
            Route.Equipment => Owner.Equipment,
            Route.Hooks when command is Command.UseLeft or Command.UseRight => Owner.HookReach,
            _ => Owner.None,
        };
    }

    private void PressFrom(Source source, Owner owner, PatrolPlayer player)
    {
        if (_down.ContainsKey(source)) return;
        var command = source.Command;
        bool first = !Active(command, owner);
        var press = new Press(owner);
        _down.Add(source, press);
        if (!first || owner == Owner.None) return;
        switch (owner)
        {
            case Owner.HookInspection: player.OpenChestHooks(source.FromGamepad); break;
            case Owner.HelmInspection: player.OpenHelmPanel(source.FromGamepad); break;
            case Owner.HookReach: player.BeginHookUse(HandFor(command)); break;
            case Owner.Equipment: PressEquipment(command, press, player); break;
            default: throw new ArgumentOutOfRangeException(nameof(owner));
        }
    }

    private static void PressEquipment(Command command, Press press, PatrolPlayer player)
    {
        switch (command)
        {
            case Command.Swap: player.Hands.SwapHands(); break;
            case Command.StowLeft:
            case Command.StowRight: BeginStow(HandFor(command), press, player); break;
            case Command.UseLeft:
            case Command.UseRight: ApplyUse(player, HandFor(command), true); break;
            default: throw new ArgumentOutOfRangeException(nameof(command));
        }
    }

    private static void BeginStow(KeeperHand hand, Press press, PatrolPlayer player)
    {
        if (player.Hands.GetHeld(hand) is { CanDropAsSalvage: true } item)
        {
            press.Salvage = item;
            press.Placement = player.HandPlacementSerial;
        }
        else player.Hands.ToggleStowed(hand);
    }

    private void ReleaseFrom(Source source, Route route, PatrolPlayer player)
    {
        if (!_down.Remove(source, out var press) || press.Owner == Owner.None) return;
        var command = source.Command;
        if (press.Salvage != null && route == Route.Equipment)
            FinishStow(HandFor(command), press, player);
        if (Active(command, press.Owner)) return;
        switch (press.Owner)
        {
            case Owner.HookInspection: player.CloseChestHooks(); break;
            case Owner.HelmInspection: player.CloseHelmPanel(animateCap: true); break;
            case Owner.HookReach when route == Route.Hooks: player.ReleaseHookUse(HandFor(command)); break;
            case Owner.Equipment when command is Command.UseLeft or Command.UseRight:
                ApplyUse(player, HandFor(command), false);
                break;
        }
    }

    private static void FinishStow(KeeperHand hand, Press press, PatrolPlayer player)
    {
        if (!StillHoldingSalvage(hand, press, player)) return;
        if (press.HeldSeconds >= SalvageDropSeconds) player.TryDropSalvage(hand, press.Salvage);
        else player.Hands.ToggleStowed(hand);
    }

    private static bool StillHoldingSalvage(KeeperHand hand, Press press, PatrolPlayer player) =>
        player.HandPlacementSerial == press.Placement && ReferenceEquals(player.Hands.GetHeld(hand), press.Salvage)
        && ReferenceEquals(player.Hands.GetEquipped(hand), press.Salvage);

    internal void Advance(double seconds, PatrolPlayer player)
    {
        foreach (var (source, press) in _down)
        {
            if (press.Salvage == null) continue;
            if (StillHoldingSalvage(HandFor(source.Command), press, player)) press.HeldSeconds += seconds;
            else press.Salvage = null;
        }
    }

    // A mode can revoke the press while the physical source remains down.
    private void Revoke(Owner owner)
    {
        foreach (var press in _down.Values)
        {
            if (press.Owner != owner) continue;
            press.Owner = Owner.None;
            press.Salvage = null;
        }
    }

    internal void CancelEquipment(PatrolPlayer player)
    {
        Revoke(Owner.Equipment);
        ApplyUse(player, KeeperHand.Left, false);
        ApplyUse(player, KeeperHand.Right, false);
    }

    internal void CancelInspection()
    {
        Revoke(Owner.HookInspection);
        CancelHookUse();
    }

    internal void CancelHookUse() => Revoke(Owner.HookReach);

    internal void CancelHelmInspection() => Revoke(Owner.HelmInspection);

    internal void Reconcile()
    {
        // The OS can clear an individual device state without delivering its release to the window.
        foreach (var (source, _) in _down)
            if (!source.StillPressed) _down.Remove(source);
    }

    internal (bool Pointer, bool Gamepad) HookUseSources(KeeperHand hand)
    {
        bool pointer = false, gamepad = false;
        var command = hand == KeeperHand.Left ? Command.UseLeft : Command.UseRight;
        foreach (var (source, press) in _down)
        {
            if (source.Command != command || press.Owner != Owner.HookReach) continue;
            if (source.FromGamepad) gamepad = true;
            else pointer = true;
        }
        return (pointer, gamepad);
    }

    private bool Active(Command command, Owner owner)
    {
        foreach (var (source, press) in _down)
            if (source.Command == command && press.Owner == owner) return true;
        return false;
    }

    private static KeeperHand HandFor(Command command) => command switch
    {
        Command.UseLeft or Command.StowLeft => KeeperHand.Left,
        Command.UseRight or Command.StowRight => KeeperHand.Right,
        _ => throw new ArgumentOutOfRangeException(nameof(command)),
    };

    private static void ApplyUse(PatrolPlayer player, KeeperHand hand, bool pressed)
    {
        bool handled = player.HandleBoatHookUse(hand, pressed) || player.HandleHelmUse(hand, pressed);
        if (pressed && !handled) handled = player.HandleHeldTreatment(hand);
        if (!pressed || !handled && player.CanStartHeldUse(hand)) player.Hands.SetUsing(hand, pressed);
    }
}
