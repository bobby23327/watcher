using Godot;
using System.Collections.Generic;
using Kind = PatrolInteractionKind;

internal sealed partial class PatrolInteraction
{
    private enum SelectionPhase { Idle, Pressed, Choosing }
    private const int MaximumCandidates = 32;
    private const float SelectionHoldSeconds = .22f;
    private const int NoSelection = -1;
    private readonly List<PatrolInteractionChoice> _stackChoices = new(MaximumCandidates);
    private Source? _selectionSource;
    private SelectionPhase _selectionPhase;
    private float _selectionTime;
    private bool _confirmedHold;
    private PatrolInteractionChoice _selected, _pendingSelection;
    private StackPreview _preview;

    private readonly record struct ChoiceId(Kind Kind, Node3D Target, string StableId)
    {
        internal ChoiceId(PatrolInteractionChoice choice) : this(choice.Kind, choice.Target, choice.StableId) { }
    }

    private readonly record struct StackPreview(int Count, int Index, bool Choosing, ChoiceId Previous, ChoiceId Selected, ChoiceId Next);

    internal static void OfferCandidate(List<PatrolInteractionChoice> choices, PatrolInteractionChoice choice)
    {
        if (!choice.Offered || !choice.HasLiveTarget) return;
        var id = new ChoiceId(choice);
        foreach (var offered in choices)
            if (new ChoiceId(offered) == id) return;
        int index = 0;
        while (index < choices.Count && !choice.Outranks(choices[index])) index++;
        if (index == MaximumCandidates) return;
        if (choices.Count == MaximumCandidates) choices.RemoveAt(MaximumCandidates - 1);
        choices.Insert(index, choice);
    }

    private static bool CanBrowseChoice(PatrolInteractionChoice choice) => choice.CanPresentFocus || choice.Kind is
        Kind.ClimbLadder or Kind.RetryPlacement or Kind.RetryGeometry;

    private bool ViewingTelescope => _player.TelescopeRaise > 0f ||
        _player.Hands.GetHeld(KeeperHand.Left) is TelescopeItem { IsUsing: true } ||
        _player.Hands.GetHeld(KeeperHand.Right) is TelescopeItem { IsUsing: true };

    private bool SelectionAvailable => !_player.InspectingHooks && !_player.UsingHelmPanel && !ViewingTelescope;

    private bool ReceiveSelector(InputEvent input, Source source, bool enabled, bool pressed, out bool consumed)
    {
        consumed = enabled;
        if (_selectionSource == source)
        {
            if (!pressed) ReleaseSelection(enabled);
            return true;
        }
        if (!pressed || _selectionSource.HasValue || input is not InputEventKey || !input.IsAction(_use.Action) ||
            !ControlBinding.TryReadEvent(input, out var binding) ||
            binding != ControlBindingRuntime.ReadForPrompt(_use.Action, BindingDevice.KeyboardMouse)) return false;
        // Continuous telegraph hold starts immediately on key down instead of opening the scroll selector.
        if (enabled && _stackChoices.Count == 1 && _stackChoices[0].Kind == Kind.HoldEvacTelegraph) return false;
        _selectionSource = source;
        if (!enabled || !SelectionAvailable) return true;
        if (input.IsAction(ControlCatalog.Climb)) _interactionClaimedClimbPress = true;
        if (_confirmedHold) ClearHeld(_use);
        if (_stackChoices.Count == 0) return true;
        _selected = _stackChoices[0];
        _selectionPhase = SelectionPhase.Pressed;
        _selectionTime = 0f;
        return true;
    }

    private void ReleaseSelection(bool enabled)
    {
        if (enabled && _selectionPhase != SelectionPhase.Idle && SelectionAvailable) _pendingSelection = _selected;
        _selectionSource = null;
        _selectionPhase = SelectionPhase.Idle;
        _selected = default;
    }

    internal bool ReceiveSelectionWheel(InputEvent input)
    {
        if (_selectionPhase != SelectionPhase.Choosing || !SelectionAvailable || _stackChoices.Count == 0 ||
            input is not InputEventMouseButton { Pressed: true } wheel) return false;
        int direction = wheel.ButtonIndex switch { MouseButton.WheelDown => 1, MouseButton.WheelUp => -1, _ => 0 };
        if (direction == 0) return false;
        int index = FindChoice(_selected);
        if (index == NoSelection) CancelSelector();
        else _selected = _stackChoices[WrapChoice(index + direction)];
        return true;
    }

    private int WrapChoice(int index) => (index + _stackChoices.Count) % _stackChoices.Count;

    private int FindChoice(PatrolInteractionChoice choice)
    {
        if (!choice.Offered) return NoSelection;
        var id = new ChoiceId(choice);
        for (int i = 0; i < _stackChoices.Count; i++)
            if (new ChoiceId(_stackChoices[i]) == id) return i;
        return NoSelection;
    }

    private void AdvanceSelector(float delta)
    {
        if (!SelectionAvailable || (_selected.Offered && FindChoice(_selected) == NoSelection))
        {
            CancelSelector();
            return;
        }
        if (_selectionPhase == SelectionPhase.Pressed && (_selectionTime += delta) >= SelectionHoldSeconds)
            _selectionPhase = SelectionPhase.Choosing;
        var pending = _pendingSelection;
        _pendingSelection = default;
        int index = FindChoice(pending);
        if (index == NoSelection) return;
        var choice = _stackChoices[index];
        if (choice.Sustained)
        {
            ClearHeld(_use);
            _use.Held = choice;
            _confirmedHold = true;
        }
        else Execute(choice, held: false);
        ReadFocus();
    }

    private void ReconcileSelector()
    {
        if (_selectionSource is { } source && !source.StillPressed) ReleaseSelection(enabled: false);
    }

    private void CancelSelector()
    {
        _selectionPhase = SelectionPhase.Idle;
        _pendingSelection = _selected = default;
    }

    private (PatrolInteractionChoice Choice, Binding Binding, bool Engaged) VisibleSelectorFocus()
    {
        var focus = VisibleFocus();
        if (focus.Engaged || !SelectionAvailable || _stackChoices.Count == 0) return focus;
        int index = _selectionPhase == SelectionPhase.Idle ? 0 : FindChoice(_selected);
        if (index == NoSelection) return default;
        var choice = _stackChoices[index];
        return choice.CanPresentFocus ? (choice, _use, false) : default;
    }

    internal void RefreshStackLabels()
    {
        _preview = default;
        if (SelectionAvailable && _stackChoices.Count > 0) PublishInteractionStack();
        else _player.PresentInteractionStack(default);
    }

    private void PublishInteractionStack()
    {
        int count = SelectionAvailable ? _stackChoices.Count : 0;
        int index = count == 0 ? NoSelection : _selectionPhase == SelectionPhase.Idle ? 0 : FindChoice(_selected);
        bool choosing = index != NoSelection && _selectionPhase == SelectionPhase.Choosing && count > 1;
        var current = index == NoSelection ? default : new ChoiceId(_stackChoices[index]);
        var previous = choosing && count > 2 ? new ChoiceId(_stackChoices[WrapChoice(index - 1)]) : default;
        var next = choosing ? new ChoiceId(_stackChoices[WrapChoice(index + 1)]) : default;
        var preview = count == 0 ? default : new StackPreview(count, index, choosing, previous, current, next);
        if (_preview == preview) return;
        _preview = preview;
        _player.PresentInteractionStack(count == 0 ? default : new PatrolInteractionStackView(count, index, choosing,
            ChoiceLabel(previous), ChoiceLabel(current), ChoiceLabel(next)));
    }

    private static string ChoiceLabel(ChoiceId choice) =>
        choice.Kind == Kind.None ? null : PatrolInteractionLabel.For(choice.Kind, choice.Target);
}
