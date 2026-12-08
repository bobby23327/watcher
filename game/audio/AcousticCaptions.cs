using Godot;
using System;

internal enum AcousticCaptionPriority { Environment, Essential, Interaction, Dialogue }

public partial class AcousticCaptions : CanvasLayer
{
    private const int CaptionLayer = 4;
    private const int CaptionFontSize = 19;
    private const float BottomInsetPixels = 76f;
    private const float CaptionWidthPixels = 480f;
    private const float MinimumDirectionDistance = 0.25f;
    private static readonly Color CaptionOutlineColor = new(0.01f, 0.03f, 0.05f, 0.96f);
    private static readonly Color CaptionShadowColor = new(0.0f, 0.01f, 0.025f, 0.72f);
    private static readonly string[] DirectionKeys =
    [
        "UI_CAPTION_FORWARD", "UI_CAPTION_FORWARD_RIGHT", "UI_CAPTION_RIGHT", "UI_CAPTION_BACK_RIGHT",
        "UI_CAPTION_BACK", "UI_CAPTION_BACK_LEFT", "UI_CAPTION_LEFT", "UI_CAPTION_FORWARD_LEFT",
    ];

    private CenterContainer _placement;
    private PanelContainer _background;
    private StyleBoxFlat _backing;
    private Label _cue;
    private string _cueText, _directionKey;
    private double _remaining;
    private AcousticCaptionPriority _priority;
    private CaptionPreferences _appearance = CaptionPreferences.Defaults;
    private bool _presenting = true;
    private bool _publishedDialogueActive;

    internal bool HasActiveDialogue => _remaining > 0 && _priority == AcousticCaptionPriority.Dialogue;
    internal event Action<bool> DialogueActiveChanged;

    public override void _Ready()
    {
        Layer = CaptionLayer;
        _placement = new CenterContainer { Name = "Placement", MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_placement);
        _placement.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _placement.GrowVertical = Control.GrowDirection.Begin;
        _placement.OffsetTop = -BottomInsetPixels;
        _placement.OffsetBottom = -BottomInsetPixels;
        BuildCue();
        ResizeCue();
        GetViewport().SizeChanged += ResizeCue;
        AudioPreferences.Changed += UpdatePreferences;
        UiText.LanguageChanged += HideCue;
        HideCue();
    }

    private void BuildCue()
    {
        _background = new PanelContainer { Name = "Caption", MouseFilter = Control.MouseFilterEnum.Ignore };
        _backing = new StyleBoxFlat
        {
            BgColor = _appearance.BackgroundColor,
            ContentMarginLeft = 24, ContentMarginRight = 24, ContentMarginTop = 9, ContentMarginBottom = 9,
        };
        _backing.SetCornerRadiusAll(4);
        _background.AddThemeStyleboxOverride("panel", _backing);
        _placement.AddChild(_background);
        _cue = new Label { Name = "Cue", HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        _cue.AddThemeFontSizeOverride("font_size", CaptionFontSize);
        _cue.AddThemeColorOverride("font_color", InkThemePalette.Abyssal.TextPrimary);
        _cue.AddThemeColorOverride("font_outline_color", CaptionOutlineColor);
        _cue.AddThemeConstantOverride("outline_size", 4);
        _cue.AddThemeColorOverride("font_shadow_color", CaptionShadowColor);
        _cue.AddThemeConstantOverride("shadow_offset_x", 0);
        _cue.AddThemeConstantOverride("shadow_offset_y", 2);
        _cue.AddThemeConstantOverride("shadow_outline_size", 4);
        _background.AddChild(_cue);
    }

    public override void _ExitTree()
    {
        DialogueActiveChanged = null;
        _publishedDialogueActive = false;
        AudioPreferences.Changed -= UpdatePreferences;
        UiText.LanguageChanged -= HideCue;
        var viewport = GetViewport();
        if (IsInstanceValid(_cue) && IsInstanceValid(viewport)) viewport.SizeChanged -= ResizeCue;
    }

    public override void _Process(double delta)
    {
        _remaining -= delta;
        if (_remaining <= 0) HideCue();
    }

    internal void ShowCue(string text, Camera3D listener = null, Vector3? source = null, float seconds = 2.5f,
        AcousticCaptionPriority priority = AcousticCaptionPriority.Environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!float.IsFinite(seconds) || seconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!Enum.IsDefined(priority))
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown acoustic caption priority.");
        if (source is { } position && (!position.IsFinite() || !IsInstanceValid(listener)))
            throw new ArgumentException("Directional captions need a finite position and a live listener.", nameof(source));
        if (!CanShow(priority)) return;
        string direction = source.HasValue ? DirectionKey(listener, source.Value) : null;
        if (_remaining > 0 && _priority == priority && _cueText == text && _directionKey == direction) return;
        (_cueText, _directionKey) = (text, direction);
        _priority = priority;
        _remaining = seconds;
        SyncBacking();
        RefreshCue();
        _placement.Show();
        SetProcess(true);
        SyncDialogueActive();
    }

    private void SyncBacking() =>
        _backing.BgColor = _remaining > 0 && _priority == AcousticCaptionPriority.Dialogue
            ? Colors.Transparent
            : _appearance.BackgroundColor;

    private bool CanShow(AcousticCaptionPriority priority) =>
        _presenting && AudioPreferences.Current.Captions
        && (!_appearance.EssentialOnly || priority >= AcousticCaptionPriority.Essential)
        && (_remaining <= 0 || priority >= _priority);

    private void RefreshCue()
    {
        _cue.Text = _appearance.ShowDirection && _directionKey != null
            ? $"{UiText.Label(_directionKey)} · {_cueText}" : _cueText;
        ResizeCue();
    }

    private static string DirectionKey(Camera3D listener, Vector3 source)
    {
        var listenerPose = listener.GlobalTransform;
        var difference = source - listenerPose.Origin;
        float right = difference.Dot(listenerPose.Basis.X.Normalized());
        float forward = difference.Dot(-listenerPose.Basis.Z.Normalized());
        if (new Vector2(right, forward).LengthSquared() < MinimumDirectionDistance * MinimumDirectionDistance) return null;
        int sector = Mathf.RoundToInt(Mathf.Atan2(right, forward) / (Mathf.Tau / DirectionKeys.Length));
        return DirectionKeys[(sector + DirectionKeys.Length) % DirectionKeys.Length];
    }

    private void ResizeCue()
    {
        var viewport = GetViewport();
        if (!IsInstanceValid(viewport)) return;
        float width = viewport.GetVisibleRect().Size.X;
        float textWidth = _cue.GetThemeFont("font").GetStringSize(_cue.Text, fontSize: _cue.GetThemeFontSize("font_size")).X;
        float widthLimit = Mathf.Min(CaptionWidthPixels * _appearance.TextScale, width * 0.75f);
        _cue.CustomMinimumSize = new(Mathf.Ceil(Mathf.Min(textWidth, widthLimit)), 0f);
    }

    internal void UseSeaInk(Theme theme) => _placement.Theme = theme;

    internal void ApplyAppearance(UiPreferences preferences)
    {
        if (_appearance == preferences.Captions) return;
        _appearance = preferences.Captions;
        _cue.AddThemeFontSizeOverride("font_size", _appearance.ScaleFontSize(CaptionFontSize));
        SyncBacking();
        if (_remaining <= 0) return;
        if (_appearance.EssentialOnly && _priority < AcousticCaptionPriority.Essential) HideCue();
        else RefreshCue();
    }

    internal void SetPresenting(bool presenting)
    {
        _presenting = presenting;
        Visible = presenting;
        SetProcess(presenting && _remaining > 0);
    }

    private void UpdatePreferences(AudioPreferences preferences)
    {
        if (!preferences.Captions) HideCue();
    }

    private void HideCue()
    {
        _remaining = 0;
        _cueText = _directionKey = null;
        _priority = AcousticCaptionPriority.Environment;
        SyncBacking();
        _placement.Hide();
        SetProcess(false);
        SyncDialogueActive();
    }

    private void SyncDialogueActive()
    {
        bool active = HasActiveDialogue;
        if (_publishedDialogueActive == active) return;
        _publishedDialogueActive = active;
        DialogueActiveChanged?.Invoke(active);
    }
}
