using Godot;
using System;
using System.Collections.Generic;

internal partial class NarrativeOverlay : Control
{
    private enum Content { None, Caption, Note }

    private const float NoteSeconds = 3.5f;
    private const float CaptionDriftPixels = 0.9f;
    private const float CaptionDriftRate = 12f;
    private readonly Queue<string> _queuedNotes = new();
    private string _speaker, _caption, _note;
    private Content _shown;
    private Vector2 _wind;
    private float _noteRemaining, _timeVisible, _voltageSag;
    private float _integrity = 1f;
    private float _inkOpacity = 1f;
    private int _noteFontSize = NoteFontSize;
    private CaptionPreferences _captionAppearance = CaptionPreferences.Defaults;
    private InkQualityTier _inkQuality = InkQualityTier.Balanced;
    private bool _presenting = true;
    private bool _motion = true;
    private bool _stableText = true;
    private bool _reduceFlashes;
    private bool _bound;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildVisuals();
        Resized += Layout;
        ThemeChanged += Layout;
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
    }

    internal void ApplyAppearance(bool motion, bool stableText, float inkOpacity)
    {
        if (!float.IsFinite(inkOpacity) || inkOpacity < UiPreferences.MinInkOpacity || inkOpacity > UiPreferences.MaxInkOpacity)
            throw new ArgumentOutOfRangeException(nameof(inkOpacity), inkOpacity, "Ink opacity must be within the settings range.");
        if (_motion == motion && _stableText == stableText && _inkOpacity == inkOpacity) return;
        _motion = motion;
        _stableText = stableText;
        _inkOpacity = inkOpacity;
        if (_ink != null) _ink.SetAppearance(EffectiveInkOpacity(), !_motion, _reduceFlashes);
        if (_shown == Content.None) return;
        UpdateProcessing();
        UpdateTextDrift();
    }

    internal void ApplyAppearance(UiPreferences preferences)
    {
        _reduceFlashes = preferences.ReduceFlashes;
        ApplyAppearance(preferences.AnimateInterface, preferences.StableSubtitles, preferences.InkOpacity);
        int noteSize = preferences.ScaleFontSize(NoteFontSize);
        if (_captionAppearance == preferences.Captions && _noteFontSize == noteSize) return;
        _captionAppearance = preferences.Captions;
        _noteFontSize = noteSize;
        if (_ink != null) _ink.SetAppearance(EffectiveInkOpacity(), !_motion, _reduceFlashes);
        if (_shown != Content.None) ShowMessage();
    }

    internal void ApplyConditions(Vector2 windInView, float voltageSag)
    {
        if (!windInView.IsFinite() || windInView.LengthSquared() > 1.0001f)
            throw new ArgumentOutOfRangeException(nameof(windInView), "Screen wind must be within the unit circle.");
        ValidateUnitInterval(voltageSag, nameof(voltageSag));
        if (_wind == windInView && _voltageSag == voltageSag) return;
        _wind = windInView;
        _voltageSag = voltageSag;
        _ink?.SetWind(_wind, _wind.Length());
        if (_shown == Content.Caption) _signal?.QueueRedraw();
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
        if (wordsChanged) Refresh();
    }

    internal void SetSignalIntegrity(float integrity)
    {
        ValidateUnitInterval(integrity, nameof(integrity));
        if (_integrity == integrity) return;
        _integrity = integrity;
        if (_shown != Content.Caption) return;
        _signal?.QueueRedraw();
        UpdateTextDrift();
    }

    internal void ClearCaption()
    {
        if (_caption == null) return;
        _caption = null;
        TakeNextNote();
        Refresh();
    }

    internal void QueueNote(string text)
    {
        RequireBound();
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        _queuedNotes.Enqueue(text);
        if (TakeNextNote()) Refresh();
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        Refresh();
    }

    internal void ResetImmediate()
    {
        _shown = Content.None;
        _note = null;
        _caption = null;
        _queuedNotes.Clear();
        _ink?.ResetImmediate();
        Hide();
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        float seconds = (float)delta;
        if (_shown == Content.Note && !AdvanceNote(seconds)) return;
        if (!_motion) return;
        _timeVisible += seconds;
        if (!_stableText && _shown == Content.Caption) UpdateTextDrift();
    }

    private bool AdvanceNote(float seconds)
    {
        _noteRemaining -= seconds;
        if (_noteRemaining > 0f) return true;
        _note = null;
        TakeNextNote();
        Refresh(restart: true);
        return false;
    }

    private bool TakeNextNote()
    {
        if (_note != null || _caption != null || !_queuedNotes.TryDequeue(out _note)) return false;
        _noteRemaining = NoteSeconds;
        return true;
    }

    private void Refresh(bool restart = false)
    {
        var next = Content.None;
        if (_presenting && _caption != null) next = Content.Caption;
        else if (_presenting && _note != null) next = Content.Note;
        bool changed = next != _shown || restart;
        if (changed)
        {
            _timeVisible = 0f;
            _shown = next;
        }
        UpdateProcessing();
        if (_shown == Content.None)
        {
            if (_ink != null && _ink.IsOpenOrOpening) _ink.CloseModal(onClosed: HideWhenDormant);
            else Hide();
            return;
        }
        Show();
        ShowMessage();
        PresentInk(changed);
    }

    private void HideWhenDormant()
    {
        if (_shown == Content.None) Hide();
    }

    private void UpdateProcessing() =>
        SetProcess(_shown == Content.Note || (_shown == Content.Caption && _motion && !_stableText));

    private void RequireBound()
    {
        if (!_bound) throw new InvalidOperationException("Bind the narrative overlay before showing messages.");
    }

    private float EffectiveInkOpacity() => _shown == Content.Caption
        ? (_captionAppearance.BackgroundOpacity <= 0f ? 0f : Mathf.Clamp(_inkOpacity * (0.45f + 0.55f * _captionAppearance.BackgroundOpacity), 0f, 1.5f))
        : _inkOpacity;

    private static void ValidateUnitInterval(float value, string parameter)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
            throw new ArgumentOutOfRangeException(parameter, "Expected a finite value from zero to one.");
    }
}
