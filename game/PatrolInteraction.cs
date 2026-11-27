using Godot;
using System;
using System.Collections.Generic;

internal enum PatrolInteractionKind
{
    None, LeaveHelm, RetryPlacement, RetryShore, TakeHelm, Board, StepAshore,
    PushDoor, Observe, Anchor, Tie, TuneBearing, OperateBench,
}

internal readonly record struct PatrolInteractionChoice(PatrolInteractionKind Kind, Node3D Target,
    string Prompt = "", float Facing = 0f, float DistanceSquared = 0f, string StableId = "")
{
    private enum Priority { Fallback, Nearby, VoyageState }
    internal bool Offered => Kind != PatrolInteractionKind.None;
    internal bool Sustained => Kind is PatrolInteractionKind.PushDoor or PatrolInteractionKind.Observe;

    private Priority Rank => Kind switch
    {
        PatrolInteractionKind.LeaveHelm or PatrolInteractionKind.RetryPlacement or PatrolInteractionKind.RetryShore => Priority.VoyageState,
        PatrolInteractionKind.Observe => Priority.Fallback,
        _ => Priority.Nearby,
    };

    internal static PatrolInteractionChoice Aim(PatrolInteractionKind kind, Node3D target, Vector3 point,
        Camera3D eye, string stableId, string prompt = "")
    {
        var offset = point - eye.GlobalPosition;
        return new(kind, target, prompt, (-eye.GlobalBasis.Z).Dot(offset.Normalized()), offset.LengthSquared(), stableId);
    }

    internal bool Matches(PatrolInteractionChoice other) => Offered && Kind == other.Kind && ReferenceEquals(Target, other.Target);

    internal bool Outranks(PatrolInteractionChoice other)
    {
        if (!Offered) return false;
        if (!other.Offered) return true;
        if (Rank != other.Rank) return Rank > other.Rank;
        if (Facing != other.Facing) return Facing > other.Facing;
        if (DistanceSquared != other.DistanceSquared) return DistanceSquared < other.DistanceSquared;
        return string.CompareOrdinal(StableId, other.StableId) < 0;
    }
}

internal sealed class PatrolInteraction : IDisposable
{
    private sealed class Binding(string action)
    {
        internal StringName Action { get; } = new(action);
        internal int PressedSources;
        internal PatrolInteractionChoice Focus, Pending, Held;
        internal bool SelectOnNextStep;
        internal string Prompt => PressedSources == 0 ? Focus.Prompt : Held.Prompt;
        private string _presentedPrompt;

        internal bool PromptChanged()
        {
            if (Prompt == _presentedPrompt) return false;
            _presentedPrompt = Prompt;
            return true;
        }

        internal void Clear()
        {
            Focus = default;
            Pending = default;
            Held = default;
            SelectOnNextStep = false;
        }
    }

    private enum SourceKind { PhysicalKey, LogicalKey, ControllerButton, MappedAction }
    private readonly record struct Source(SourceKind Kind, int Device, long Code, StringName Action = null,
        KeyLocation Location = KeyLocation.Unspecified)
    {
        internal bool StillPressed => Kind switch
        {
            SourceKind.PhysicalKey => Input.IsPhysicalKeyPressed((Key)Code),
            SourceKind.LogicalKey => Input.IsKeyPressed((Key)Code),
            SourceKind.ControllerButton => Input.IsJoyButtonPressed(Device, (JoyButton)Code),
            SourceKind.MappedAction => Input.IsActionPressed(Action),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };

        internal static bool TryFrom(InputEvent input, out Source source)
        {
            switch (input)
            {
                case InputEventKey { PhysicalKeycode: not Key.None } key:
                    source = new(SourceKind.PhysicalKey, key.Device, (long)key.PhysicalKeycode, Location: key.Location);
                    return true;
                case InputEventKey { Keycode: not Key.None } key:
                    source = new(SourceKind.LogicalKey, key.Device, (long)key.Keycode, Location: key.Location);
                    return true;
                case InputEventJoypadButton pad:
                    source = new(SourceKind.ControllerButton, pad.Device, (long)pad.ButtonIndex);
                    return true;
                case InputEventAction action:
                    source = new(SourceKind.MappedAction, action.Device, 0, action.Action);
                    return true;
                default:
                    source = default;
                    return false;
            }
        }
    }

    private readonly Binding _use = new("patrol_interact");
    private readonly Binding _equipment = new("voyage_beacon");
    private readonly Binding _anchor = new("voyage_anchor");
    private readonly Binding _tie = new("voyage_tie");
    private readonly Binding[] _bindings;
    private readonly Dictionary<Source, Binding> _down = new();
    private readonly Dictionary<FacilityBench, string> _benches = new();
    private readonly PatrolPlayer _player;
    private readonly WatchStation _station;
    private readonly PatrolStormInteraction _storm;
    private readonly ScopedSceneNodes _facilities;
    private VoyageRuntime _voyage;
    private FacilityBench _focusedBench;

    internal PatrolInteraction(PatrolPlayer player, WatchStation station, PatrolStormInteraction storm)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(storm);
        (_player, _station, _storm) = (player, station, storm);
        _bindings = [_use, _equipment, _anchor, _tie];
        foreach (var binding in _bindings)
            if (!InputMap.HasAction(binding.Action)) throw new InvalidOperationException($"Missing {binding.Action}.");
        _facilities = new(station, node => node is FacilityBench, RegisterBench, RemoveBench);
        _storm.DoorLeaving += ForgetTarget;
    }

    internal bool HasVoyage => _voyage != null;
    internal string Prompt { get; private set; } = "";

    private IEnumerable<string> NonemptyPrompts()
    {
        foreach (var binding in _bindings)
            if (!string.IsNullOrEmpty(binding.Prompt)) yield return binding.Prompt;
    }

    internal void AttachVoyage(VoyageRuntime voyage)
    {
        ArgumentNullException.ThrowIfNull(voyage);
        if (HasVoyage) throw new InvalidOperationException("Patrol interaction already has a voyage.");
        _voyage = voyage;
    }

    internal void DetachVoyage(VoyageRuntime voyage)
    {
        if (!ReferenceEquals(_voyage, voyage)) return;
        Cancel();
        _voyage = null;
    }

    internal bool Receive(InputEvent input, bool acceptsInput)
    {
        if (!Source.TryFrom(input, out var source)) return false;
        bool enabled = acceptsInput && (_voyage?.AllowsInteractionInput ?? _player.HasControlInput);
        if (_down.TryGetValue(source, out var pressed))
        {
            if (!input.IsPressed()) Release(source, pressed);
            return enabled;
        }
        if (!input.IsPressed() || input.IsEcho()) return false;
        var binding = FindBinding(input, enabled);
        if (binding == null) return false;
        _down.Add(source, binding);
        if (binding.PressedSources++ == 0 && enabled) QueueChoice(binding);
        return enabled;
    }

    private void QueueChoice(Binding binding)
    {
        var choice = binding.Focus;
        // The streamer can register collision after presenting a retry prompt and before receiving E.
        if (choice.Kind == PatrolInteractionKind.RetryShore && !_voyage.CanRetryShore) choice = default;
        binding.Pending = choice;
        binding.SelectOnNextStep = !choice.Offered;
    }

    private Binding FindBinding(InputEvent input, bool enabled)
    {
        Binding first = null;
        foreach (var binding in _bindings)
        {
            if (!input.IsAction(binding.Action)) continue;
            if (enabled && binding.Focus.Offered) return binding;
            first ??= binding;
        }
        return first;
    }

    private void Release(Source source, Binding binding)
    {
        _down.Remove(source);
        if (--binding.PressedSources != 0) return;
        binding.Held = default;
        if (binding.Pending.Sustained) binding.Pending = default;
    }

    internal void ReconcileInput()
    {
        // Godot can clear keyboard state when the window loses focus without delivering key-up events.
        foreach (var (source, binding) in _down)
            if (!source.StillPressed) Release(source, binding);
    }

    internal void Step()
    {
        _facilities.Flush();
        ReadFocus();
        foreach (var binding in _bindings) Advance(binding);
        var doorFocus = _use.PressedSources == 0 ? _use.Focus : _use.Held;
        _storm.PresentInteraction(_use.Held.Kind, doorFocus.Kind == PatrolInteractionKind.PushDoor);
        FocusBench(_equipment.Focus.Target as FacilityBench);
        RefreshPrompt();
    }

    private void Advance(Binding binding)
    {
        if (binding.Held.Offered && (!_player.HasControlInput || !_storm.CanContinue(binding.Held.Kind)))
        {
            binding.Held = default;
            _storm.CancelInteraction();
        }
        var pending = binding.SelectOnNextStep ? binding.Focus : binding.Pending;
        binding.SelectOnNextStep = false;
        binding.Pending = default;
        if (!pending.Matches(binding.Focus)) return;
        if (binding == _use && pending.Kind != PatrolInteractionKind.Observe) _storm.CancelInteraction();
        if (pending.Sustained)
        {
            if (binding.PressedSources > 0) binding.Held = pending;
        }
        else
        {
            if (pending.Target is FacilityBench bench) bench.Operate();
            else _voyage.ExecuteInteraction(pending.Kind);
            ReadFocus();
        }
    }

    private void ReadFocus()
    {
        (_use.Focus, _equipment.Focus, _anchor.Focus, _tie.Focus) = _voyage?.InteractionChoices() ?? default;
        if (!_player.HasControlInput || !_storm.CanUseOnFoot || (_voyage?.IsPlacing ?? false)) return;
        var door = _storm.DoorChoice();
        if (door.Outranks(_use.Focus)) _use.Focus = door;
        if (!_use.Focus.Offered) _use.Focus = new(PatrolInteractionKind.Observe, _player);
        foreach (var (bench, stableId) in _benches)
        {
            if (bench.IsQueuedForDeletion()) continue;
            var choice = bench.Choice(_player.Lens, stableId);
            if (choice.Outranks(_equipment.Focus)) _equipment.Focus = choice;
        }
    }

    internal void Cancel()
    {
        foreach (var binding in _bindings) binding.Clear();
        _storm.CancelInteraction();
        FocusBench(null);
        RefreshPrompt();
    }

    private void RefreshPrompt()
    {
        bool changed = false;
        foreach (var binding in _bindings) changed |= binding.PromptChanged();
        if (changed) Prompt = string.Join("  ·  ", NonemptyPrompts());
    }

    private void RegisterBench(Node node) => _benches.Add((FacilityBench)node, _station.GetPathTo(node).ToString());

    private void RemoveBench(Node node)
    {
        var bench = (FacilityBench)node;
        if (!_benches.Remove(bench)) return;
        ForgetTarget(bench);
        if (ReferenceEquals(_focusedBench, bench)) FocusBench(null);
    }

    private void ForgetTarget(Node3D target)
    {
        foreach (var binding in _bindings)
        {
            if (ReferenceEquals(binding.Focus.Target, target)) binding.Focus = default;
            if (ReferenceEquals(binding.Pending.Target, target)) binding.Pending = default;
            if (ReferenceEquals(binding.Held.Target, target)) binding.Held = default;
        }
    }

    private void FocusBench(FacilityBench bench)
    {
        if (ReferenceEquals(_focusedBench, bench)) return;
        if (GodotObject.IsInstanceValid(_focusedBench)) _focusedBench.ShowReadout(false);
        _focusedBench = bench;
        _focusedBench?.ShowReadout(true);
    }

    public void Dispose()
    {
        Cancel();
        _facilities.Dispose();
        _storm.DoorLeaving -= ForgetTarget;
    }
}
