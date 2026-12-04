using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ControlBindings
{
    private const string LegacyHooks = "keeper_inspect_hooks", LegacyHelmPanel = "voyage_panel";
    private const string SchemaKey = "binding_schema";
    private const int CurrentSchema = 1;
    private static readonly ControlBinding[] LegacyPadInspectionAlternatives =
        [ControlBinding.Button(JoyButton.RightShoulder), ControlBinding.Button(JoyButton.RightStick),
            ControlBinding.Button(JoyButton.DpadDown)];
    private readonly Dictionary<BindingSlot, ControlBinding> _bindings;
    private static readonly BindingSlot[] Slots = ControlCatalog.Slots().ToArray();
    internal static readonly BindingSlot KeyboardInteraction = Slots.Single(slot =>
        slot.Action.Command == ControlCommand.Interact && slot.Device == BindingDevice.KeyboardMouse);

    private ControlBindings(Dictionary<BindingSlot, ControlBinding> bindings) => _bindings = bindings;

    internal static ControlBindings Defaults { get; } = new(Slots.ToDictionary(slot => slot, slot => slot.Default));
    internal ControlBinding this[BindingSlot slot] => _bindings[slot];

    internal static ControlBindings Read(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bindings = new ControlBindings(Slots.ToDictionary(slot => slot, slot => ReadBinding(state, slot.ConfigKey, slot.Default)));
        foreach (var slot in Slots)
            if (slot.Action.Command == ControlCommand.Inspect && !state.HasSectionKey(ControlPreferences.Section, slot.ConfigKey))
                bindings.MigrateInspection(state, slot);
        int schema = ReadSchema(state);
        if (schema == 0) bindings.MigrateInteractionDefault();
        foreach (var slot in Slots)
        {
            if (!slot.CanUse(bindings[slot]))
                throw new InvalidDataException($"Input binding at {ControlPreferences.Section}/{slot.ConfigKey} is unavailable for this action.");
            foreach (var conflict in bindings.Conflicts(slot, bindings[slot]))
                throw new InvalidDataException($"Conflicting bindings '{slot.ConfigKey}' and '{conflict.ConfigKey}'.");
        }
        return bindings;
    }

    private static int ReadSchema(ConfigFile state)
    {
        var value = state.GetValue(ControlPreferences.Section, SchemaKey, 0);
        if (value.VariantType != Variant.Type.Int || value.AsInt64() is < 0 or > CurrentSchema)
            throw new InvalidDataException($"Unsupported input binding schema at {ControlPreferences.Section}/{SchemaKey}.");
        return value.AsInt32();
    }

    private void MigrateInteractionDefault()
    {
        var slot = KeyboardInteraction;
        if (this[slot] == ControlCatalog.LegacyInteraction && !Conflicts(slot, slot.Default).Any())
            _bindings[slot] = slot.Default;
    }

    private void MigrateInspection(ConfigFile state, BindingSlot slot)
    {
        bool pad = slot.Device == BindingDevice.Gamepad;
        var oldHooksDefault = pad ? ControlBinding.Button(JoyButton.Back) : ControlBinding.Keyboard(Key.Alt);
        var oldHelmDefault = pad ? ControlBinding.Button(JoyButton.LeftStick) : ControlBinding.Keyboard(Key.Space);
        var hooks = ReadBinding(state, BindingSlot.ConfigKeyFor(LegacyHooks, slot.Device), oldHooksDefault);
        var helm = ReadBinding(state, BindingSlot.ConfigKeyFor(LegacyHelmPanel, slot.Device), oldHelmDefault);
        // The old actions could use a key that conflicts in the other context.
        ControlBinding[] candidates = [hooks == oldHooksDefault ? default : hooks,
            helm == oldHelmDefault ? default : helm, slot.Default, hooks, helm];
        if (!UseAvailableInspection(slot, candidates) && pad)
            UseAvailableInspection(slot, LegacyPadInspectionAlternatives);
    }

    private bool UseAvailableInspection(BindingSlot slot, ControlBinding[] candidates)
    {
        foreach (var candidate in candidates)
            if (slot.CanUse(candidate) && !Conflicts(slot, candidate).Any())
            {
                _bindings[slot] = candidate;
                return true;
            }
        return false;
    }

    private static ControlBinding ReadBinding(ConfigFile state, string key, ControlBinding fallback)
    {
        if (!state.HasSectionKey(ControlPreferences.Section, key)) return fallback;
        var stored = state.GetValue(ControlPreferences.Section, key);
        if (stored.VariantType != Variant.Type.String)
            throw new InvalidDataException($"Expected String at {ControlPreferences.Section}/{key}, found {stored.VariantType}.");
        return ControlBinding.Decode(stored.AsString());
    }

    internal void Write(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.SetValue(ControlPreferences.Section, SchemaKey, CurrentSchema);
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
