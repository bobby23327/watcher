#nullable enable
using Godot;
using System;

internal readonly record struct ObjectiveSubItemView(string Id, string Text, bool Completed);

internal readonly record struct ObjectiveView(string Id, string Text, ObjectiveSubItemView[] SubItems)
{
    internal static ObjectiveView Single(string id, string text) => new(id, text, Array.Empty<ObjectiveSubItemView>());
}

internal sealed partial class ObjectiveTrackerHud : Control
{
    internal enum DisplayPhase { Hidden, Entering, Active, Settled, Completing, Exiting }

    internal const float IdleOpacity = 0.72f;
    internal const float StrikeDurationSeconds = 0.30f;
    internal const float CompleteHoldSeconds = 0.85f;
    internal const float ExitDurationSeconds = 0.26f;
    internal const float EnterDurationSeconds = 0.34f;
    internal const float ActiveBrightSeconds = 4.5f;
    internal const float DimTransitionSeconds = 0.90f;
    internal const float PulseDurationSeconds = 0.65f;

    private const int MaxSubItems = 4;
    private const float ReducedCompletionSeconds = 0.35f;
    private const float EnterTravel = 14f, ExitTravel = 6f, PulseTravel = 3f;

    private readonly float[] _subItemStrikeElapsed = new float[MaxSubItems];
    private ObjectiveSnapshot _current = new();
    private ObjectiveSnapshot _pendingNext = new();
    private double _phaseElapsed;
    private double _pulseElapsed = PulseDurationSeconds;
    private bool _presenting = true;
    private bool _animate = true;
    private bool _instantCompletion;

    internal DisplayPhase CurrentPhase { get; private set; } = DisplayPhase.Hidden;
    internal string? CurrentObjectiveId => _current.Id;
    internal bool HasObjective => CurrentObjectiveId != null;
    internal bool IsFinishingClear => InCompletion && _pendingNext.Id == null;
    internal float VisualOpacity => CurrentPhase switch
    {
        DisplayPhase.Hidden => 0f,
        DisplayPhase.Entering => InkModalController.EaseOutCubic(Fraction(_phaseElapsed, EnterDurationSeconds)),
        DisplayPhase.Active => Mathf.Lerp(1f, IdleOpacity, FadeFraction(_phaseElapsed - ActiveBrightSeconds, DimTransitionSeconds)),
        DisplayPhase.Settled => IdleOpacity,
        DisplayPhase.Exiting => 1f - FadeFraction(_phaseElapsed, ExitDurationSeconds),
        _ => 1f,
    };
    internal float PrimaryStrikeProgress => CurrentPhase switch
    {
        DisplayPhase.Completing => _instantCompletion ? 1f : StrikeProgress(_phaseElapsed),
        DisplayPhase.Exiting => 1f,
        _ => 0f,
    };

    private bool InCompletion => CurrentPhase is DisplayPhase.Completing or DisplayPhase.Exiting;
    private bool NeedsTick => CurrentPhase is DisplayPhase.Entering or DisplayPhase.Active or DisplayPhase.Completing or DisplayPhase.Exiting;
    private bool Pulsing => _pulseElapsed < PulseDurationSeconds;
    private float PulseStrength => Pulsing ? Mathf.Sin(Mathf.Pi * Fraction(_pulseElapsed, PulseDurationSeconds)) : 0f;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        LayoutDirection = LayoutDirectionEnum.Ltr;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildVisuals();
        Resized += LayoutContent;
        ThemeChanged += LayoutContent;
        VisibilityChanged += OnVisibilityChanged;
        RefreshContent();
        SyncPresentation();
    }

    private void OnVisibilityChanged()
    {
        if (IsVisibleInTree()) _marks?.FlushRedraw();
        SyncProcessing();
    }

    internal float GetSubItemStrikeProgress(string id)
    {
        int index = _current.FindSubItem(id);
        return index >= 0 ? StrikeProgress(_subItemStrikeElapsed[index]) : 0f;
    }

    internal void ApplyAppearance(UiPreferences preferences)
    {
        ApplyFontSizes(preferences);
        if (preferences.AnimateInterface == _animate) return;
        _animate = preferences.AnimateInterface;
        if (!_animate) ReduceMotion();
        SyncPresentation();
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        SyncPresentation();
    }

    internal void SetObjectiveImmediate(ObjectiveView? view)
    {
        if (view is not { } next)
        {
            ResetImmediate();
            return;
        }
        Validate(next);
        _pendingNext.Set(next);
        InstallPending(DisplayPhase.Settled);
        SyncPresentation();
    }

    internal void ShowObjective(ObjectiveView view, bool completePrevious)
    {
        Validate(view);
        if (InCompletion)
        {
            _pendingNext.Set(view);
            return;
        }
        if (CurrentObjectiveId == view.Id) UpdateCurrent(view);
        else
        {
            _pendingNext.Set(view);
            if (HasObjective && completePrevious) BeginCompletion();
            else InstallPending(_animate ? DisplayPhase.Entering : DisplayPhase.Settled);
        }
        SyncPresentation();
    }

    internal void CompleteAndClear()
    {
        _pendingNext.Clear();
        if (!HasObjective || InCompletion) return;
        if (_animate) BeginCompletion();
        else ClearCurrent();
        SyncPresentation();
    }

    internal void RefreshText(ObjectiveView view)
    {
        Validate(view);
        _pendingNext.RefreshText(view);
        if (!_current.RefreshText(view)) return;
        RefreshContent();
        SyncVisuals();
    }

    internal void PulseCurrent()
    {
        if (CurrentPhase is not (DisplayPhase.Active or DisplayPhase.Settled)) return;
        if (!Pulsing) _pulseElapsed = 0d;
        SetPhase(DisplayPhase.Active);
        SyncPresentation();
    }

    internal void ResetImmediate()
    {
        _pendingNext.Clear();
        ClearCurrent();
        SyncPresentation();
    }

    public override void _Process(double delta)
    {
        if (!_presenting || !NeedsTick) return;
        bool phaseChanged = false;
        while (delta > 0d && NeedsTick)
        {
            double remaining = PhaseDuration() - _phaseElapsed;
            double elapsed = Math.Min(delta, remaining);
            _phaseElapsed += elapsed;
            AdvanceEffects(elapsed);
            if (elapsed < remaining) break;
            delta -= elapsed;
            AdvancePhase();
            phaseChanged = true;
        }
        if (phaseChanged) SyncPresentation();
        else SyncVisuals();
    }

    private double PhaseDuration() => CurrentPhase switch
    {
        DisplayPhase.Entering => EnterDurationSeconds,
        DisplayPhase.Active => _animate ? (double)ActiveBrightSeconds + DimTransitionSeconds
            : _phaseElapsed + PulseDurationSeconds - _pulseElapsed,
        DisplayPhase.Completing => _instantCompletion ? ReducedCompletionSeconds
            : (double)StrikeDurationSeconds + CompleteHoldSeconds,
        DisplayPhase.Exiting => ExitDurationSeconds,
        _ => throw new InvalidOperationException($"Objective phase {CurrentPhase} has no duration."),
    };

    private void AdvanceEffects(double elapsed)
    {
        if (Pulsing) _pulseElapsed = Math.Min(PulseDurationSeconds, _pulseElapsed + elapsed);
        bool finishing = CurrentPhase == DisplayPhase.Completing;
        for (int i = 0; i < _current.Count; i++)
        {
            if ((!finishing && !_current.Items[i].Completed) || _subItemStrikeElapsed[i] == StrikeDurationSeconds) continue;
            _subItemStrikeElapsed[i] = Math.Min(StrikeDurationSeconds, _subItemStrikeElapsed[i] + (float)elapsed);
        }
    }

    private void AdvancePhase()
    {
        switch (CurrentPhase)
        {
            case DisplayPhase.Entering: SetPhase(DisplayPhase.Active); break;
            case DisplayPhase.Active: SetPhase(DisplayPhase.Settled); break;
            case DisplayPhase.Completing when !_instantCompletion: SetPhase(DisplayPhase.Exiting); break;
            case DisplayPhase.Completing:
            case DisplayPhase.Exiting: StartNextOrClear(); break;
            default: throw new InvalidOperationException($"Objective phase {CurrentPhase} cannot advance.");
        }
    }

    private void SetPhase(DisplayPhase phase)
    {
        CurrentPhase = phase;
        _phaseElapsed = 0d;
    }

    private void UpdateCurrent(ObjectiveView view)
    {
        Span<float> nextStrikes = stackalloc float[MaxSubItems];
        bool layoutChanged = _current.Text != view.Text || _current.Count != view.SubItems.Length;
        bool newlyCompleted = false;
        for (int i = 0; i < view.SubItems.Length; i++)
        {
            var item = view.SubItems[i];
            int previous = _current.FindSubItem(item.Id);
            bool startStrike = item.Completed && previous >= 0 && !_current.Items[previous].Completed;
            newlyCompleted |= startStrike;
            layoutChanged |= i >= _current.Count || _current.Items[i].Text != item.Text;
            nextStrikes[i] = UpdatedStrikeTime(item, previous, startStrike);
        }
        nextStrikes[..view.SubItems.Length].CopyTo(_subItemStrikeElapsed);
        _current.Set(view);
        if (layoutChanged) RefreshContent();
        if (_animate && newlyCompleted && CurrentPhase != DisplayPhase.Entering) SetPhase(DisplayPhase.Active);
    }

    private float UpdatedStrikeTime(ObjectiveSubItemView item, int previous, bool startStrike)
    {
        if (!item.Completed) return 0f;
        if (!_animate || previous < 0) return StrikeDurationSeconds;
        return startStrike ? 0f : _subItemStrikeElapsed[previous];
    }

    private void InstallPending(DisplayPhase phase)
    {
        (_current, _pendingNext) = (_pendingNext, _current);
        _pendingNext.Clear();
        _pulseElapsed = PulseDurationSeconds;
        SetPhase(phase);
        SettleSubItemStrikes();
        RefreshContent();
    }

    private void ClearCurrent()
    {
        if (!HasObjective) return;
        _current.Clear();
        _pulseElapsed = PulseDurationSeconds;
        SetPhase(DisplayPhase.Hidden);
        RefreshContent();
    }

    private void BeginCompletion()
    {
        _pulseElapsed = PulseDurationSeconds;
        _instantCompletion = !_animate;
        SetPhase(DisplayPhase.Completing);
        if (_instantCompletion) SettleSubItemStrikes();
    }

    private void StartNextOrClear()
    {
        if (_pendingNext.Id == null) ClearCurrent();
        else InstallPending(_animate ? DisplayPhase.Entering : DisplayPhase.Settled);
    }

    private void SettleSubItemStrikes()
    {
        for (int i = 0; i < _current.Count; i++)
            _subItemStrikeElapsed[i] = InCompletion || _current.Items[i].Completed ? StrikeDurationSeconds : 0f;
    }

    private void ReduceMotion()
    {
        SettleSubItemStrikes();
        if (CurrentPhase == DisplayPhase.Exiting) StartNextOrClear();
        else if (CurrentPhase == DisplayPhase.Completing) ReduceCompletionMotion();
        else if (!Pulsing && CurrentPhase is (DisplayPhase.Entering or DisplayPhase.Active)) SetPhase(DisplayPhase.Settled);
    }

    private void ReduceCompletionMotion()
    {
        if (_pendingNext.Id == null)
        {
            ClearCurrent();
            return;
        }
        if (_instantCompletion) return;
        _instantCompletion = true;
        _phaseElapsed = Math.Max(0d, _phaseElapsed - StrikeDurationSeconds);
        if (_phaseElapsed >= ReducedCompletionSeconds) StartNextOrClear();
    }

    private void SyncPresentation()
    {
        if (_content == null) return;
        bool visible = _presenting && HasObjective;
        if (!visible && Visible) Hide();
        SyncVisuals();
        if (visible && !Visible) Show();
        if (visible) _marks.FlushRedraw();
        SyncProcessing();
    }

    private void SyncProcessing() => SetProcess(NeedsTick && IsVisibleInTree());

    private static float Fraction(double seconds, float duration) => (float)Math.Clamp(seconds / duration, 0d, 1d);
    private static float FadeFraction(double seconds, float duration) => Mathf.SmoothStep(0f, 1f, Fraction(seconds, duration));
    private static float StrikeProgress(double seconds) => InkModalController.EaseOutCubic(Fraction(seconds, StrikeDurationSeconds));

    private static void Validate(ObjectiveView view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view.Id, nameof(view.Id));
        ArgumentException.ThrowIfNullOrWhiteSpace(view.Text, nameof(view.Text));
        ArgumentNullException.ThrowIfNull(view.SubItems, nameof(view.SubItems));
        if (view.SubItems.Length > MaxSubItems)
            throw new ArgumentOutOfRangeException(nameof(view.SubItems), view.SubItems.Length, "An objective supports at most four sub-items.");
        foreach (var item in view.SubItems)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Id, nameof(item.Id));
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Text, nameof(item.Text));
        }
    }

    private sealed class ObjectiveSnapshot
    {
        private const int StrikeLineCapacity = 128;
        private readonly StrikeLine[] _defaultLines = new StrikeLine[StrikeLineCapacity];
        private StrikeLine[]? _largeTextLines;

        internal readonly ObjectiveSubItemView[] Items = new ObjectiveSubItemView[MaxSubItems];
        internal string? Id { get; private set; }
        internal string Text { get; private set; } = string.Empty;
        internal int Count { get; private set; }
        internal StrikeLine[] StrikeLines => _largeTextLines ?? _defaultLines;

        internal void Set(ObjectiveView view)
        {
            int count = view.SubItems.Length;
            view.SubItems.AsSpan().CopyTo(Items);
            if (count < Count) Array.Clear(Items, count, Count - count);
            Id = view.Id;
            Text = view.Text;
            Count = count;
            ReserveStrikeLines();
        }

        internal void Clear()
        {
            Array.Clear(Items, 0, Count);
            Id = null;
            Text = string.Empty;
            Count = 0;
            _largeTextLines = null;
        }

        internal int FindSubItem(string id)
        {
            for (int i = 0; i < Count; i++)
                if (Items[i].Id == id) return i;
            return -1;
        }

        internal bool RefreshText(ObjectiveView view)
        {
            if (Id != view.Id) return false;
            bool changed = Text != view.Text;
            Text = view.Text;
            foreach (var item in view.SubItems)
            {
                int index = FindSubItem(item.Id);
                if (index < 0 || Items[index].Text == item.Text) continue;
                Items[index] = Items[index] with { Text = item.Text };
                changed = true;
            }
            if (changed) ReserveStrikeLines();
            return changed;
        }

        private void ReserveStrikeLines()
        {
            // One grapheme per line is the upper bound, even after a viewport resize.
            int capacity = Text.Length;
            for (int i = 0; i < Count; i++) capacity = checked(capacity + Items[i].Text.Length);
            if (capacity <= StrikeLineCapacity) _largeTextLines = null;
            else if (capacity > StrikeLines.Length) _largeTextLines = new StrikeLine[capacity];
        }
    }
}
