using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ControlBindings
{
    private readonly Dictionary<BindingSlot, ControlBinding> _bindings;
    private static readonly BindingSlot[] Slots = ControlCatalog.Slots().ToArray();

    private ControlBindings(Dictionary<BindingSlot, ControlBinding> bindings) => _bindings = bindings;

    internal static ControlBindings Defaults { get; } = new(Slots.ToDictionary(slot => slot, slot => slot.Default));
    internal ControlBinding this[BindingSlot slot] => _bindings[slot];

    internal static ControlBindings Read(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bindings = new ControlBindings(Slots.ToDictionary(slot => slot, slot => ReadBinding(state, slot)));
        foreach (var slot in Slots)
        {
            if (!slot.CanUse(bindings[slot]))
                throw new InvalidDataException($"Input binding at {ControlPreferences.Section}/{slot.ConfigKey} is unavailable for this action.");
            foreach (var conflict in bindings.Conflicts(slot, bindings[slot]))
                throw new InvalidDataException($"Conflicting bindings '{slot.ConfigKey}' and '{conflict.ConfigKey}'.");
        }
        return bindings;
    }

    private static ControlBinding ReadBinding(ConfigFile state, BindingSlot slot)
    {
        if (!state.HasSectionKey(ControlPreferences.Section, slot.ConfigKey)) return slot.Default;
        var stored = state.GetValue(ControlPreferences.Section, slot.ConfigKey);
        if (stored.VariantType != Variant.Type.String)
            throw new InvalidDataException($"Expected String at {ControlPreferences.Section}/{slot.ConfigKey}, found {stored.VariantType}.");
        return ControlBinding.Decode(stored.AsString());
    }

    internal void Write(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        foreach (var slot in Slots)
            state.SetValue(ControlPreferences.Section, slot.ConfigKey, this[slot].Encode());
    }

    internal static ControlBindings Capture()
    {
        ControlBindingRuntime.EnsureActions();
        return new(Slots.ToDictionary(slot => slot, slot => ControlBindingRuntime.Read(slot.Action.Name(slot.Device), slot.Device)));
    }

    internal BindingProposal Propose(BindingSlot slot, ControlBinding candidate)
    {
        if (!slot.CanUse(candidate)) throw new ArgumentException("This binding cannot control the action.", nameof(candidate));
        var conflicts = Conflicts(slot, candidate).ToArray();
        var replacement = new ControlBindings(new(_bindings) { [slot] = candidate });
        foreach (var conflict in conflicts)
        {
            ControlBinding previous = this[slot];
            if (conflict.CanUse(previous) && !replacement.Conflicts(conflict, previous).Any())
                replacement._bindings[conflict] = previous;
            else if (conflict.CanUse(default))
                replacement._bindings[conflict] = default;
            else return new BindingProposal.Unavailable(conflicts);
        }
        return new BindingProposal.Available(replacement, conflicts);
    }

    internal IEnumerable<BindingSlot> Differences(ControlBindings other) =>
        Slots.Where(slot => this[slot] != other[slot]);

    private IEnumerable<BindingSlot> Conflicts(BindingSlot slot, ControlBinding binding) =>
        binding.Assigned
            ? Slots.Where(other => slot != other && this[other] == binding && !ControlCatalog.CanShare(slot, other, binding))
            : [];
}

internal abstract record BindingProposal(BindingSlot[] ConflictingSlots)
{
    internal sealed record Available(ControlBindings Bindings, BindingSlot[] Conflicts) : BindingProposal(Conflicts);
    internal sealed record Unavailable(BindingSlot[] Conflicts) : BindingProposal(Conflicts);
}
