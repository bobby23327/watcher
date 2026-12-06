using Godot;
using System;
using System.Collections.Generic;

internal enum SideNoticeKind { LogEntry, Task, Tip }

internal partial class NarrativeOverlay : Control
{
    private readonly record struct SideNoticeEntry(SideNoticeKind Kind, string Text);

    internal const float LogEntrySeconds = 7.6f;
    internal const float TaskHintSeconds = 9.6f;
    internal const float TipHintSeconds = 7.6f;
    internal const float PostDialogueDelaySeconds = 0.4f;
    internal const float BetweenNoticesDelaySeconds = 0.3f;
    private const float SameFrameGraceSeconds = 0.05f;
    private const int MaxQueuedSideNotices = 16;
    private const float SideSlideSeconds = 0.26f;
    private const float SideSlidePixels = 22f;
    private const float CaptionDriftPixels = 0.9f;
    private const float CaptionDriftRate = 12f;

    private readonly List<SideNoticeEntry> _queuedSideNotices = new(MaxQueuedSideNotices);
    private string _speaker, _caption;
    private SideNoticeEntry? _activeSideNotice;
    private Vector2 _wind;
    private float _captionTimeVisible, _voltageSag;
    private float _sideRemaining, _sideVisibleElapsed, _sideSlideElapsed, _sideDelayRemaining;
    private float _integrity = 1f;
    private float _inkOpacity = 1f;
    private int _sideBodyFontSize = SideBodyFontSize;
    private int _sideTagFontSize = SideTagFontSize;
    private CaptionPreferences _captionAppearance = CaptionPreferences.Defaults;
    private InkQualityTier _inkQuality = InkQualityTier.Balanced;
    private bool _presenting = true;
    private bool _motion = true;
    private bool _stableText = true;
    private bool _reduceFlashes;
    private bool _bound;
    private bool _captionShown;
    private bool _sideShown;
    private bool _dialogueBusy;
    private bool _wasDialogueBlocking;

    private bool IsDialogueBlocking => _dialogueBusy || _caption != null;
    private bool NeedsSideDelayTick =>
        _presenting && !_activeSideNotice.HasValue && _queuedSideNotices.Count > 0 && !IsDialogueBlocking && _sideDelayRemaining > 0f;
    internal bool HasActiveSideNotice => _activeSideNotice.HasValue;
    internal int QueuedSideNoticeCount => _queuedSideNotices.Count;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildVisuals();
        Resized += LayoutAll;
        ThemeChanged += LayoutAll;
        Hide();
        SetProcess(false);
    }

    internal void Bind()
    {
        if (!IsNodeReady()) throw new InvalidOperationException("Add the narrative overlay to the tree before binding.");
        if (_bound) throw new InvalidOperationException("The narrative overlay is already bound.");
        _bound = true;
        BindInk();
    }

    internal void SetInkQuality(InkQualityTier quality)
    {
        _inkQuality = quality;
        _sideInk?.SetQuality(quality);
    }

    internal void ApplyAppearance(bool motion, bool stableText, float inkOpacity)
    {
        if (!float.IsFinite(inkOpacity) || inkOpacity < UiPreferences.MinInkOpacity || inkOpacity > UiPreferences.MaxInkOpacity)
            throw new ArgumentOutOfRangeException(nameof(inkOpacity), inkOpacity, "Ink opacity must be within the settings range.");
        if (_motion == motion && _stableText == stableText && _inkOpacity == inkOpacity) return;
        _motion = motion;
        _stableText = stableText;
        _inkOpacity = inkOpacity;
        SyncInkAppearance();
        if (_captionShown) UpdateTextDrift();
        if (_sideShown && !_motion) FinishSideSlide();
        UpdateProcessing();
    }

    internal void ApplyAppearance(UiPreferences preferences)
    {
        bool flashesChanged = _reduceFlashes != preferences.ReduceFlashes;
        _reduceFlashes = preferences.ReduceFlashes;
        ApplyAppearance(preferences.AnimateInterface, preferences.StableSubtitles, preferences.InkOpacity);
        if (flashesChanged) SyncInkAppearance();

        int bodySize = preferences.ScaleFontSize(SideBodyFontSize);
        int tagSize = preferences.ScaleFontSize(SideTagFontSize);
        bool captionChanged = _captionAppearance != preferences.Captions;
        bool sideFontChanged = _sideBodyFontSize != bodySize || _sideTagFontSize != tagSize;
        if (!captionChanged && !sideFontChanged) return;

        _captionAppearance = preferences.Captions;
        _sideBodyFontSize = bodySize;
        _sideTagFontSize = tagSize;
        if (captionChanged && _captionShown) ShowCaptionContent();
        if (sideFontChanged && _sideShown) ShowSideNoticeContent();
    }

    internal void ApplyConditions(Vector2 windInView, float voltageSag)
    {
        if (!windInView.IsFinite() || windInView.LengthSquared() > 1.0001f)
            throw new ArgumentOutOfRangeException(nameof(windInView), "Screen wind must be within the unit circle.");
        ValidateUnitInterval(voltageSag, nameof(voltageSag));
        if (_wind == windInView && _voltageSag == voltageSag) return;
        _wind = windInView;
        _voltageSag = voltageSag;
        _sideInk?.SetWind(_wind, _wind.Length());
    }

    internal void SetDialogueBusy(bool busy)
    {
        if (_dialogueBusy == busy) return;
        _dialogueBusy = busy;
        SyncDialogueGate();
    }

    internal void SetCaption(string speaker, string text, float integrity)
    {
        RequireBound();
        ArgumentException.ThrowIfNullOrWhiteSpace(speaker);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        SetSignalIntegrity(integrity);
        bool wordsChanged = _speaker != speaker || _caption != text;
        _speaker = speaker;
        _caption = text;
        SyncDialogueGate();
        if (wordsChanged || !_captionShown) RefreshCaption(restarted: !_captionShown);
    }

    internal void SetSignalIntegrity(float integrity)
    {
        ValidateUnitInterval(integrity, nameof(integrity));
        if (_integrity == integrity) return;
        _integrity = integrity;
        if (_captionShown) UpdateTextDrift();
    }

    internal void ClearCaption()
    {
        if (_caption == null) return;
        _caption = null;
        _speaker = null;
        RefreshCaption(restarted: false);
        SyncDialogueGate();
    }

    internal void QueueNote(string text) => QueueSideNotice(SideNoticeKind.LogEntry, text);

    internal void QueueTaskHint(string text) => QueueSideNotice(SideNoticeKind.Task, text);

    internal void QueueTip(string text) => QueueSideNotice(SideNoticeKind.Tip, text);

    internal void QueueSideNotice(SideNoticeKind kind, string text)
    {
        RequireBound();
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var entry = new SideNoticeEntry(kind, text);
        if (_activeSideNotice == entry)
        {
            if (!IsDialogueBlocking) _sideRemaining = DurationFor(kind);
            return;
        }
        if (!EnqueueSideNotice(entry)) return;
        TryStartNextSideNotice();
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        RefreshCaption(restarted: presenting && _caption != null);
        if (presenting && !_activeSideNotice.HasValue) TryStartNextSideNotice();
        else RefreshSideNotice(restarted: presenting && _activeSideNotice.HasValue);
    }

    internal void ResetImmediate()
    {
        _captionShown = false;
        _sideShown = false;
        _dialogueBusy = false;
        _wasDialogueBlocking = false;
        _speaker = null;
        _caption = null;
        _activeSideNotice = null;
        _queuedSideNotices.Clear();
        _sideRemaining = 0f;
        _sideVisibleElapsed = 0f;
        _sideSlideElapsed = 0f;
        _sideDelayRemaining = 0f;
        _sideInk?.ResetImmediate();
        _message?.Hide();
        _sideCard?.Hide();
        Hide();
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        float seconds = (float)delta;
        if (_sideShown) AdvanceSideNotice(seconds);
        else if (NeedsSideDelayTick) AdvanceSideDelay(seconds);
        if (_captionShown && _motion)
        {
            _captionTimeVisible += seconds;
            if (!_stableText) UpdateTextDrift();
        }
    }

    private void AdvanceSideNotice(float seconds)
    {
        _sideVisibleElapsed += seconds;
        if (_motion && _sideSlideElapsed < SideSlideSeconds)
        {
            _sideSlideElapsed = Mathf.Min(SideSlideSeconds, _sideSlideElapsed + seconds);
            ApplySideSlide();
        }
        _sideRemaining -= seconds;
        if (_sideRemaining > 0f) return;
        _activeSideNotice = null;
        _sideVisibleElapsed = 0f;
        if (_queuedSideNotices.Count > 0 && !IsDialogueBlocking)
            _sideDelayRemaining = BetweenNoticesDelaySeconds;
        RefreshSideNotice(restarted: false);
    }

    private void AdvanceSideDelay(float seconds)
    {
        _sideDelayRemaining = Mathf.Max(0f, _sideDelayRemaining - seconds);
        if (_sideDelayRemaining > 0f) return;
        TryStartNextSideNotice();
    }

    private void SyncDialogueGate()
    {
        bool blocking = IsDialogueBlocking;
        if (blocking == _wasDialogueBlocking) return;
        _wasDialogueBlocking = blocking;
        if (blocking)
        {
            _sideDelayRemaining = 0f;
            DeferUnseenSideNotice();
            UpdateProcessing();
            return;
        }
        if (!_activeSideNotice.HasValue && _queuedSideNotices.Count > 0)
        {
            _sideDelayRemaining = Mathf.Max(_sideDelayRemaining, PostDialogueDelaySeconds);
            UpdateProcessing();
        }
    }

    private void DeferUnseenSideNotice()
    {
        if (_activeSideNotice is not { } active || _sideVisibleElapsed > SameFrameGraceSeconds) return;
        EnsureQueueCapacity(reserveOne: true);
        _queuedSideNotices.Insert(0, active);
        _activeSideNotice = null;
        _sideRemaining = 0f;
        _sideVisibleElapsed = 0f;
        _sideSlideElapsed = 0f;
        _sideShown = false;
        _sideCard.Hide();
        _sideInk?.ResetImmediate();
        UpdateVisibility();
    }

    private bool EnqueueSideNotice(SideNoticeEntry entry)
    {
        if (_queuedSideNotices.Contains(entry)) return false;
        if (entry.Kind == SideNoticeKind.Task)
        {
            for (int i = _queuedSideNotices.Count - 1; i >= 0; i--)
                if (_queuedSideNotices[i].Kind == SideNoticeKind.Task) _queuedSideNotices.RemoveAt(i);
        }
        EnsureQueueCapacity(reserveOne: true);
        _queuedSideNotices.Add(entry);
        return true;
    }

    private void EnsureQueueCapacity(bool reserveOne)
    {
        int limit = reserveOne ? MaxQueuedSideNotices - 1 : MaxQueuedSideNotices;
        while (_queuedSideNotices.Count > limit)
        {
            int drop = 0;
            for (int i = 0; i < _queuedSideNotices.Count; i++)
            {
                if (_queuedSideNotices[i].Kind == SideNoticeKind.Tip) { drop = i; break; }
            }
            _queuedSideNotices.RemoveAt(drop);
        }
    }

    private bool TryStartNextSideNotice()
    {
        if (!_presenting || IsDialogueBlocking || _activeSideNotice.HasValue || _sideDelayRemaining > 0f || _queuedSideNotices.Count == 0)
        {
            UpdateProcessing();
            return false;
        }
        var next = _queuedSideNotices[0];
        _queuedSideNotices.RemoveAt(0);
        _activeSideNotice = next;
        _sideRemaining = DurationFor(next.Kind);
        _sideVisibleElapsed = 0f;
        _sideSlideElapsed = 0f;
        RefreshSideNotice(restarted: true);
        return true;
    }

    private void RefreshCaption(bool restarted)
    {
        bool shouldShow = _presenting && _caption != null;
        bool changed = shouldShow != _captionShown || restarted;
        _captionShown = shouldShow;
        if (changed) _captionTimeVisible = 0f;
        if (!shouldShow)
        {
            _message.Hide();
            UpdateVisibility();
            UpdateProcessing();
            return;
        }
        Show();
        _message.Modulate = Colors.White;
        _message.Show();
        ShowCaptionContent();
        UpdateProcessing();
    }

    private void RefreshSideNotice(bool restarted)
    {
        bool shouldShow = _presenting && _activeSideNotice.HasValue;
        bool changed = shouldShow != _sideShown || restarted;
        _sideShown = shouldShow;
        if (!shouldShow)
        {
            _sideCard.Hide();
            if (!_presenting) _sideInk?.ResetImmediate();
            else if (_sideInk != null && _sideInk.IsOpenOrOpening)
            {
                if (_motion) _sideInk.CloseModal(onClosed: UpdateVisibility);
                else _sideInk.ResetImmediate();
            }
            UpdateVisibility();
            UpdateProcessing();
            return;
        }
        Show();
        _sideCard.Show();
        if (changed) _sideSlideElapsed = _motion ? 0f : SideSlideSeconds;
        ShowSideNoticeContent();
        PresentSideInk(changed);
        ApplySideSlide();
        UpdateProcessing();
    }

    private void UpdateVisibility()
    {
        bool sideInkActive = _sideInk != null && _sideInk.Phase != InkModalPhase.Dormant;
        Visible = _captionShown || _sideShown || sideInkActive;
    }

    private void UpdateProcessing() =>
        SetProcess(_sideShown || NeedsSideDelayTick || (_captionShown && _motion && !_stableText));

    private void RequireBound()
    {
        if (!_bound) throw new InvalidOperationException("Bind the narrative overlay before showing messages.");
    }

    private static float DurationFor(SideNoticeKind kind) => kind switch
    {
        SideNoticeKind.Task => TaskHintSeconds,
        SideNoticeKind.Tip => TipHintSeconds,
        SideNoticeKind.LogEntry => LogEntrySeconds,
        _ => LogEntrySeconds,
    };

    private static void ValidateUnitInterval(float value, string parameter)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
            throw new ArgumentOutOfRangeException(parameter, "Expected a finite value from zero to one.");
    }
}
