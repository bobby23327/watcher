using Godot;
using System;
using System.Collections.Generic;

internal enum SideNoticeKind { LogEntry, Task, Tip }

internal partial class NarrativeOverlay : Control
{
    private readonly record struct SideNoticeEntry(SideNoticeKind Kind, string Text);

    private const float LogEntrySeconds = 3.8f;
    private const float TaskHintSeconds = 4.8f;
    private const float SideSlideSeconds = 0.26f;
    private const float SideSlidePixels = 22f;
    private const float CaptionDriftPixels = 0.9f;
    private const float CaptionDriftRate = 12f;

    private readonly Queue<SideNoticeEntry> _queuedSideNotices = new();
    private string _speaker, _caption;
    private SideNoticeEntry? _activeSideNotice;
    private Vector2 _wind;
    private float _captionTimeVisible, _voltageSag;
    private float _sideRemaining, _sideSlideElapsed;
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
        _ink?.SetQuality(quality);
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
        _reduceFlashes = preferences.ReduceFlashes;
        ApplyAppearance(preferences.AnimateInterface, preferences.StableSubtitles, preferences.InkOpacity);
        int bodySize = preferences.ScaleFontSize(SideBodyFontSize);
        int tagSize = preferences.ScaleFontSize(SideTagFontSize);
        if (_captionAppearance == preferences.Captions && _sideBodyFontSize == bodySize && _sideTagFontSize == tagSize) return;
        _captionAppearance = preferences.Captions;
        _sideBodyFontSize = bodySize;
        _sideTagFontSize = tagSize;
        SyncInkAppearance();
        if (_captionShown) ShowCaptionContent();
        if (_sideShown) ShowSideNoticeContent();
    }

    internal void ApplyConditions(Vector2 windInView, float voltageSag)
    {
        if (!windInView.IsFinite() || windInView.LengthSquared() > 1.0001f)
            throw new ArgumentOutOfRangeException(nameof(windInView), "Screen wind must be within the unit circle.");
        ValidateUnitInterval(voltageSag, nameof(voltageSag));
        if (_wind == windInView && _voltageSag == voltageSag) return;
        _wind = windInView;
        _voltageSag = voltageSag;
        float gale = _wind.Length();
        _ink?.SetWind(_wind, gale);
        _sideInk?.SetWind(_wind, gale);
        if (_captionShown) _signal?.QueueRedraw();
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
        if (wordsChanged || !_captionShown) RefreshCaption(restarted: !_captionShown);
    }

    internal void SetSignalIntegrity(float integrity)
    {
        ValidateUnitInterval(integrity, nameof(integrity));
        if (_integrity == integrity) return;
        _integrity = integrity;
        if (!_captionShown) return;
        _signal?.QueueRedraw();
        UpdateTextDrift();
    }

    internal void ClearCaption()
    {
        if (_caption == null) return;
        _caption = null;
        RefreshCaption(restarted: false);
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
            _sideRemaining = DurationFor(kind);
            return;
        }
        _queuedSideNotices.Enqueue(entry);
        if (TakeNextSideNotice()) RefreshSideNotice(restarted: true);
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        RefreshCaption(restarted: presenting && _caption != null);
        RefreshSideNotice(restarted: presenting && _activeSideNotice.HasValue);
    }

    internal void ResetImmediate()
    {
        _captionShown = false;
        _sideShown = false;
        _caption = null;
        _activeSideNotice = null;
        _queuedSideNotices.Clear();
        _sideRemaining = 0f;
        _sideSlideElapsed = 0f;
        _ink?.ResetImmediate();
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
        if (_captionShown && _motion)
        {
            _captionTimeVisible += seconds;
            if (!_stableText) UpdateTextDrift();
        }
    }

    private void AdvanceSideNotice(float seconds)
    {
        if (_motion && _sideSlideElapsed < SideSlideSeconds)
        {
            _sideSlideElapsed = Mathf.Min(SideSlideSeconds, _sideSlideElapsed + seconds);
            ApplySideSlide();
        }
        _sideRemaining -= seconds;
        if (_sideRemaining > 0f) return;
        _activeSideNotice = null;
        TakeNextSideNotice();
        RefreshSideNotice(restarted: _activeSideNotice.HasValue);
    }

    private bool TakeNextSideNotice()
    {
        if (_activeSideNotice.HasValue || !_queuedSideNotices.TryDequeue(out var next)) return false;
        _activeSideNotice = next;
        _sideRemaining = DurationFor(next.Kind);
        _sideSlideElapsed = 0f;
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
            if (_ink != null && _ink.IsOpenOrOpening)
            {
                if (_motion && _presenting) _ink.CloseModal(onClosed: UpdateVisibility);
                else _ink.ResetImmediate();
            }
            UpdateVisibility();
            UpdateProcessing();
            return;
        }
        Show();
        _message.Show();
        ShowCaptionContent();
        PresentCaptionInk(changed);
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
            if (_sideInk != null && _sideInk.IsOpenOrOpening)
            {
                if (_motion && _presenting) _sideInk.CloseModal(onClosed: UpdateVisibility);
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
        bool captionInkActive = _ink != null && _ink.Phase != InkModalPhase.Dormant;
        bool sideInkActive = _sideInk != null && _sideInk.Phase != InkModalPhase.Dormant;
        Visible = _captionShown || _sideShown || captionInkActive || sideInkActive;
    }

    private void UpdateProcessing() =>
        SetProcess(_sideShown || (_captionShown && _motion && !_stableText));

    private void RequireBound()
    {
        if (!_bound) throw new InvalidOperationException("Bind the narrative overlay before showing messages.");
    }

    private static float DurationFor(SideNoticeKind kind) =>
        kind == SideNoticeKind.Task ? TaskHintSeconds : LogEntrySeconds;

    private float EffectiveCaptionInkOpacity() =>
        _captionAppearance.BackgroundOpacity <= 0f
            ? 0f
            : Mathf.Clamp(_inkOpacity * (0.45f + 0.55f * _captionAppearance.BackgroundOpacity), 0f, 1.5f);

    private static void ValidateUnitInterval(float value, string parameter)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
            throw new ArgumentOutOfRangeException(parameter, "Expected a finite value from zero to one.");
    }
}
