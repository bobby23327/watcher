using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static ControlBindings;

internal static class ControlBindingRuntime
{
    private static readonly Dictionary<(StringName Action, BindingDevice Device), ControlBinding> Prompts = [];
    private static bool _initialized;

    internal static void EnsureActions()
    {
        if (_initialized) return;
        foreach (var slot in ControlCatalog.Slots())
        {
            var action = slot.Action.Name(slot.Device);
            if (InputMap.HasAction(action)) continue;
            if (!ControlCatalog.IsRuntimeAction(slot.Action, action))
                throw new InvalidOperationException($"Missing core input action '{action}'.");
            AddAction(slot.Action, action);
        }
        var interact = KeyboardInteraction.Action.KeyboardAction;
        if (Read(interact, KeyboardInteraction.Device) == ControlCatalog.LegacyInteraction)
            Replace(KeyboardInteraction, KeyboardInteraction.Default);
        SyncLegacyInteraction(ControlBindings.Defaults);
        _initialized = true;
    }

    private static void AddAction(ControlAction definition, StringName action)
    {
        InputMap.AddAction(action, ControlBinding.TriggerPress);
        foreach (var device in ControlCatalog.Devices)
            if (definition.Name(device) == action && definition.Default(device).Assigned)
                AddEvent(action, definition.Default(device));
    }

    internal static ControlBinding Read(StringName action, BindingDevice device)
    {
        var inputs = InputMap.ActionGetEvents(action);
        foreach (var input in inputs)
            if (ControlBinding.TryReadEvent(input, out var binding) && binding.Device == device) return binding;
        return default;
    }

    internal static ControlBinding ReadForPrompt(StringName action, BindingDevice device)
    {
        var key = (action, device);
        if (Prompts.TryGetValue(key, out var binding)) return binding;
        EnsureActions();
        if (!InputMap.HasAction(action)) throw new ArgumentException($"Unknown input action '{action}'.", nameof(action));
        binding = Read(action, device);
        Prompts.Add(key, binding);
        return binding;
    }

    internal static bool Apply(ControlBindings desired)
    {
        var current = ControlBindings.Capture();
        var changed = new HashSet<StringName>();
        foreach (var slot in current.Differences(desired))
        {
            var action = slot.Action.Name(slot.Device);
            if (changed.Add(action)) Input.ActionRelease(action);
            Replace(slot, desired[slot]);
            Prompts.Remove((action, slot.Device));
        }
        SyncLegacyInteraction(desired);
        return changed.Count != 0;
    }

    private static void SyncLegacyInteraction(ControlBindings bindings)
    {
        var action = KeyboardInteraction.Action.KeyboardAction;
        var legacy = ControlCatalog.LegacyInteraction;
        bool compatible = bindings[KeyboardInteraction] == KeyboardInteraction.Default &&
            !ControlCatalog.Slots().Any(slot => slot != KeyboardInteraction && bindings[slot] == legacy);
        foreach (var input in InputMap.ActionGetEvents(action))
        {
            if (!ControlBinding.TryReadEvent(input, out var binding) || binding != legacy) continue;
            if (!compatible && bindings[KeyboardInteraction] != legacy) InputMap.ActionEraseEvent(action, input);
            return;
        }
        if (compatible) AddEvent(action, legacy);
    }

    private static void Replace(BindingSlot slot, ControlBinding replacement)
    {
        var action = slot.Action.Name(slot.Device);
        var inputs = InputMap.ActionGetEvents(action);
        foreach (var input in inputs)
            if (ControlBinding.TryReadEvent(input, out var previous) && previous.Device == slot.Device)
                InputMap.ActionEraseEvent(action, input);
        if (!replacement.Assigned) return;
        if (replacement.Kind == ControlBindingKind.Trigger) InputMap.ActionSetDeadzone(action, ControlBinding.TriggerPress);
        AddEvent(action, replacement);
    }

    private static void AddEvent(StringName action, ControlBinding binding)
    {
        using var input = binding.AsEvent();
        InputMap.ActionAddEvent(action, input);
    }
}
