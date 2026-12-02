using Godot;
using System;
using System.Collections.Generic;

internal partial class NarrativeOverlay : Control
{
    private enum Content { None, Caption, Note }

    private const float NoteSeconds = 3.5f;
    private const float RevealSeconds = 0.28f;
    private const float NoteRecedeSeconds = 0.44f;
    private const float WindPhaseRate = 0.055f;
    private const float CaptionDriftPixels = 0.9f;
    private const float CaptionDriftRate = 12f;
    private readonly Queue<string> _queuedNotes = new();
    private string _speaker, _caption, _note;
    private Content _shown;
    private Vector2 _wind, _phase;
    private float _noteRemaining, _timeVisible, _voltageSag;
    private float _integrity = 1f;
    private float _inkOpacity = 1f;
    private int _noteFontSize = NoteFontSize;
    private CaptionPreferences _captionAppearance = CaptionPreferences.Defaults;
    private bool _presenting = true;
    private bool _motion = true;
    private bool _stableText = true;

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

    internal void Bind(ShaderMaterial ink, Shader brass)
    {
        ArgumentNullException.ThrowIfNull(ink);
        ArgumentNullException.ThrowIfNull(brass);
        if (!IsNodeReady()) throw new InvalidOperationException("Add the narrative overlay to the tree before binding.");
        if (_captionMaterial != null) throw new InvalidOperationException("The narrative overlay is already bound.");
        if (ink.Shader == null) throw new ArgumentException("A Sea Ink shader is required.", nameof(ink));
        BindMaterials(ink, brass);
    }

    internal void ApplyAppearance(bool motion, bool stableText, float inkOpacity)
    {
        if (!float.IsFinite(inkOpacity) || inkOpacity < UiPreferences.MinInkOpacity || inkOpacity > UiPreferences.MaxInkOpacity)
            throw new ArgumentOutOfRangeException(nameof(inkOpacity), inkOpacity, "Ink opacity must be within the settings range.");
        if (_motion == motion && _stableText == stableText && _inkOpacity == inkOpacity) return;
        _motion = motion;
        _stableText = stableText;
        _inkOpacity = inkOpacity;
        if (_shown == Content.None) return;
        if (!_motion) _phase = Vector2.Zero;
        UpdateProcessing();
        UpdateWeatherUniforms();
        UpdateInk();
    }

    internal void ApplyAppearance(UiPreferences preferences)
    {
        ApplyAppearance(preferences.AnimateInterface, preferences.StableSubtitles, preferences.InkOpacity);
        int noteSize = preferences.ScaleFontSize(NoteFontSize);
        if (_captionAppearance == preferences.Captions && _noteFontSize == noteSize) return;
        _captionAppearance = preferences.Captions;
        _noteFontSize = noteSize;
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
        if (_shown != Content.None) UpdateWeatherUniforms();
    }

    internal void SetCaption(string speaker, string text, float integrity)
    {
        RequireMaterials();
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
        UpdateSignalUniforms();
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
        RequireMaterials();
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

    public override void _Process(double delta)
    {
        float seconds = (float)delta;
        if (_shown == Content.Note && !AdvanceNote(seconds)) return;
        if (!_motion) return;

        bool inkMoves = _shown == Content.Note || _timeVisible < RevealSeconds || _wind != Vector2.Zero;
        _timeVisible += seconds;
        _phase += _wind * (seconds * WindPhaseRate);
        if (inkMoves) UpdateInk();
        else if (!_stableText && _shown == Content.Caption) UpdateTextDrift();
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
        if (next != _shown || restart)
        {
            _timeVisible = 0f;
            _phase = Vector2.Zero;
            _shown = next;
        }
        UpdateProcessing();
        Visible = _shown != Content.None;
        if (_shown == Content.None) return;
        ShowMessage();
        UpdateWeatherUniforms();
        UpdateInk();
    }

    private void UpdateProcessing() =>
        SetProcess(_shown == Content.Note || (_shown == Content.Caption && _motion));

    private void RequireMaterials()
    {
        if (_captionMaterial == null) throw new InvalidOperationException("Bind the narrative overlay before showing messages.");
    }

    private static void ValidateUnitInterval(float value, string parameter)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
            throw new ArgumentOutOfRangeException(parameter, "Expected a finite value from zero to one.");
    }
}
