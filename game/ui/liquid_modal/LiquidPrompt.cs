using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

internal enum LiquidPromptKind { DisplayTrial, SettingsBack, SettingsReset, ReturnToBerth, VoyageExit, KeeperRestore }
internal enum LiquidPromptSlot { Confirm, Cancel, Alternative }

internal readonly record struct LiquidPromptAction(string Label, Action Run, bool KeepOpen = false);

internal readonly record struct LiquidPromptContent(string Title, string Message, LiquidPromptAction Confirm,
    LiquidPromptAction Cancel = default, LiquidPromptAction Alternative = default,
    LiquidPromptSlot InitialFocus = LiquidPromptSlot.Confirm);

internal sealed partial class LiquidPrompt : CanvasLayer
{
    private const int ModalLayer = 30;
    private const float MaxWidth = 744f;
    private const float BaseHeight = 344f;
    private const float LargeTextHeight = 400f;
    private const float ViewportGutter = 48f;
    private static readonly Vector2 Center = new(0.5f, 0.5f);
    private static readonly Color Paper = new("#d9d3c7");
    private static readonly Color DisabledPaper = new("#92918b");
    private static readonly string[] ButtonStyles = ["normal", "hover", "pressed", "hover_pressed", "disabled", "focus"];
    private static readonly StringName[] Navigation = ["ui_accept", "ui_focus_next", "ui_focus_prev",
        "ui_left", "ui_right", "ui_up", "ui_down"];
    private static readonly string[] VoyageTextKeys = ["UI_RECOVERY", "UI_RECOVERY_EXPLAIN", "UI_CONFIRM_RETURN",
        "UI_CANCEL", "UI_SAVE_AND_EXIT", "UI_RETRY_VOYAGE_SAVE", "UI_EXIT_WITHOUT_SAVING", "UI_VOYAGE_SAVE_WAIT",
        "UI_VOYAGE_SAVE_WAITING", "UI_VOYAGE_SAVE_FAILED", "UI_VOYAGE_SAVE_FUTURE", "UI_VOYAGE_SAVE_OVERSIZED",
        "UI_SAVE_CARDS_EMPTY", "UI_VOYAGE_LOADING_LANDING", "UI_VOYAGE_BERTH_BLOCKED", "UI_RETRY_LANDING"];
    private LiquidModalController _visual;
    private ColorRect _shield;
    private Control _panel;
    private Label _title, _message;
    private LiquidPromptContent _content;
    private LiquidPromptKind? _lastKind;
    private UiPreferences _preferences = UiPreferences.Defaults;
    private Vector2 _wind;
    private float _gale, _sag;
    private CancellationTokenSource _glyphCancellation;
    private Task _glyphPreparation;

    internal LiquidPromptKind? Kind { get; private set; }
    internal LiquidRevealPhase Phase => _visual?.State.Phase ?? LiquidRevealPhase.Dormant;
    internal bool IsInteractive => Kind.HasValue && _visual.IsInteractive;

    public override void _Ready()
    {
        Layer = ModalLayer;
        ProcessMode = ProcessModeEnum.Always;
        GetViewport().SizeChanged += FitPanel;
    }

    public override void _ExitTree()
    {
        GetViewport().SizeChanged -= FitPanel;
        if (_glyphCancellation == null) return;
        _glyphCancellation.Cancel();
        _glyphPreparation.GetAwaiter().GetResult();
        _glyphCancellation.Dispose();
    }

    internal void Present(LiquidPromptKind kind, LiquidPromptContent content, Control opener = null)
    {
        ArgumentNullException.ThrowIfNull(content.Confirm.Run);
        if (Kind.HasValue) throw new InvalidOperationException($"Close the {Kind} prompt before opening {kind}.");
        EnsureVisuals();
        if (_lastKind != kind && Phase == LiquidRevealPhase.Closing) _visual.Reset();
        _lastKind = kind;
        Kind = kind;
        SetContent(content);
        _shield.Show();
        var origin = PromptOrigin(opener);
        if (_preferences.AnimateInterface) _visual.Open(origin);
        else _visual.OpenStill(origin);
    }

    internal void SetMessage(string message)
    {
        if (_message.Text != message) _message.Text = message;
    }

    internal void SetConfirmAvailable(bool available)
    {
        Choice(LiquidPromptSlot.Confirm).Available = available;
        _visual.RefreshChoices();
    }

    internal Button ButtonFor(LiquidPromptSlot slot) => Choice(slot);

    private LiquidModalChoice Choice(LiquidPromptSlot slot) => _visual.Choices[(int)slot];

    internal void Dismiss()
    {
        if (!Kind.HasValue) return;
        Kind = null;
        _content = default;
        _shield.Hide();
        if (_preferences.AnimateInterface) _visual.Close();
        else _visual.Reset();
    }

    internal bool HandleInput(InputEvent input)
    {
        if (!Kind.HasValue) return false;
        if (input.IsActionPressed("ui_cancel") || input is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start })
        {
            CancelActive();
            return true;
        }
        if (!IsInteractive) return true;
        if (input is InputEventMouse) return false;
        foreach (var action in Navigation)
            if (input.IsAction(action)) return false;
        return true;
    }

    internal void CancelActive() => Run(LiquidPromptSlot.Cancel, requireInteraction: false);

    private void Run(LiquidPromptSlot slot, bool requireInteraction = true)
    {
        if (!Kind.HasValue || (requireInteraction && (!IsInteractive || !Choice(slot).CanSelect))) return;
        var action = slot switch
        {
            LiquidPromptSlot.Confirm => _content.Confirm,
            LiquidPromptSlot.Cancel => _content.Cancel,
            LiquidPromptSlot.Alternative => _content.Alternative,
            _ => throw new ArgumentOutOfRangeException(nameof(slot)),
        };
        if (action.Run == null) return;
        if (!action.KeepOpen) Dismiss();
        action.Run();
    }

    internal void Apply(UiPreferences preferences)
    {
        _preferences = preferences;
        if (_visual == null) return;
        ApplyAppearance();
        FitPanel();
    }

    internal void SetWeather(Vector2 wind, float gale, float sag)
    {
        (_wind, _gale, _sag) = (wind, gale, sag);
        if (_visual != null) ApplyWeather();
    }

    private void ApplyWeather()
    {
        _visual.WindDir = _wind;
        _visual.WindSpeed = _gale;
        _visual.VoltageSag = _preferences.ReduceFlashes ? 0f : _sag;
    }

    internal Task PrepareGlyphs()
    {
        if (_glyphPreparation != null) return _glyphPreparation;
        EnsureVisuals();
        var font = (FontFile)_visual.Theme.DefaultFont;
        var characters = new HashSet<char>("0123456789");
        foreach (var language in Enum.GetValues<UiLanguage>())
        {
            var translation = TranslationServer.GetTranslationObject(UiText.LocaleCode(language))
                ?? throw new InvalidOperationException($"The {language} UI translation is unavailable.");
            foreach (var key in VoyageTextKeys) characters.UnionWith(translation.GetMessage(key).ToString());
            foreach (var copy in SettingsPanel.PromptCopy(language)) characters.UnionWith(copy);
        }
        _glyphCancellation = new();
        var closing = _glyphCancellation.Token;
        return _glyphPreparation = Task.Run(() => RenderGlyphs(font, characters, closing));
    }

    private static void RenderGlyphs(FontFile font, HashSet<char> characters, CancellationToken closing)
    {
        const int fontCache = 0;
        const int defaultVariation = 0;
        var size = new Vector2I(font.MsdfSize, 0);
        foreach (char character in characters)
        {
            if (closing.IsCancellationRequested) return;
            int glyph = font.GetGlyphIndex(size.X, character, defaultVariation);
            if (glyph != 0) font.RenderGlyph(fontCache, size, glyph);
        }
    }

    internal void PreparePipelines()
    {
        EnsureVisuals();
        _title.Text = UiText.Label("UI_RECOVERY");
        _message.Text = UiText.Label("UI_RECOVERY_EXPLAIN");
        Choice(LiquidPromptSlot.Confirm).Text = UiText.Label("UI_CONFIRM_RETURN");
        Choice(LiquidPromptSlot.Cancel).Text = UiText.Label("UI_CANCEL");
        Choice(LiquidPromptSlot.Alternative).Text = UiText.Label("UI_EXIT_WITHOUT_SAVING");
        _visual.Open(Center);
    }

    internal void FinishPipelinePreparation() => _visual.Reset();

    private void SetContent(LiquidPromptContent content)
    {
        _content = content;
        _title.Text = content.Title;
        _message.Text = content.Message;
        BindAction(LiquidPromptSlot.Confirm, content.Confirm);
        BindAction(LiquidPromptSlot.Cancel, content.Cancel);
        BindAction(LiquidPromptSlot.Alternative, content.Alternative);
        _visual.PreferredChoice = Choice(content.InitialFocus);
        _visual.RefreshChoices();
    }

    private void BindAction(LiquidPromptSlot slot, LiquidPromptAction action)
    {
        var button = Choice(slot);
        button.Text = action.Label ?? string.Empty;
        button.Visible = action.Run != null;
        button.Available = button.Visible;
    }

    private Vector2 PromptOrigin(Control opener)
    {
        if (opener == null) return Center;
        var localPointer = opener.GetLocalMousePosition();
        var localOrigin = new Rect2(Vector2.Zero, opener.Size).HasPoint(localPointer) ? localPointer : opener.Size * 0.5f;
        var point = opener.GetGlobalTransformWithCanvas() * localOrigin;
        var local = _panel.GetGlobalTransformWithCanvas().AffineInverse() * point;
        return (local / _panel.Size).Clamp(Vector2.Zero, Vector2.One);
    }

    private void EnsureVisuals()
    {
        if (_visual != null) return;
        _shield = new() { Name = "InputShield", Color = new Color(0.01f, 0.02f, 0.03f, 0.26f), Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        AddChild(_shield);
        _shield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _panel = new() { Name = "Panel", MouseFilter = Control.MouseFilterEnum.Ignore };
        _visual = new() { Name = "Wavefront", Visible = false, Panel = _panel, Theme = CreateTheme(), RuleY = 0.33f,
            Interaction = LiquidModalInteraction.RevealedPanel };
        _visual.AddChild(_panel);
        BuildContent();
        AddChild(_visual);
        _visual.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        ApplyAppearance();
        FitPanel();
    }

    private void BuildContent()
    {
        _panel.Size = new(MaxWidth, BaseHeight);
        _title = AddLabel("Title", 0.12f, 0.31f);
        _message = AddLabel("Message", 0.36f, 0.66f);
        var actions = new HFlowContainer { Name = "Choices", Alignment = FlowContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        _panel.AddChild(actions);
        SetBounds(actions, 0.68f, 0.89f);
        actions.AddThemeConstantOverride("h_separation", 14);
        _visual.TextLayers = [_title, _message];
        _visual.Choices = [AddChoice(actions, LiquidPromptSlot.Confirm), AddChoice(actions, LiquidPromptSlot.Cancel),
            AddChoice(actions, LiquidPromptSlot.Alternative)];
    }

    private Label AddLabel(string name, float top, float bottom)
    {
        var label = new Label { Name = name, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _panel.AddChild(label);
        SetBounds(label, top, bottom);
        return label;
    }

    private LiquidModalChoice AddChoice(HFlowContainer parent, LiquidPromptSlot slot)
    {
        var button = new LiquidModalChoice { Name = slot.ToString(), CustomMinimumSize = new Vector2(134f, 44f) };
        parent.AddChild(button);
        button.Pressed += () => Run(slot);
        return button;
    }

    private static void SetBounds(Control control, float top, float bottom)
    {
        // Godot clamps each leading anchor to its opposite edge.
        control.SetAnchorAndOffset(Side.Right, 0.91f, 0f);
        control.SetAnchorAndOffset(Side.Bottom, bottom, 0f);
        control.SetAnchorAndOffset(Side.Left, 0.09f, 0f);
        control.SetAnchorAndOffset(Side.Top, top, 0f);
    }

    private void ApplyAppearance()
    {
        _visual.ReduceMotion = !_preferences.AnimateInterface;
        _visual.SetInkOpacity(_preferences.InkOpacity);
        _title.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(32));
        _message.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(22));
        foreach (var button in _visual.Choices)
            button.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(21));
        ApplyWeather();
    }

    private void FitPanel()
    {
        if (_visual == null) return;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        Vector2 target = new(MaxWidth, Mathf.Lerp(BaseHeight, LargeTextHeight,
            Mathf.InverseLerp(UiPreferences.DefaultTextScale, UiPreferences.MaxTextScale, _preferences.TextScale)));
        _panel.Size = (viewport - new Vector2(ViewportGutter, ViewportGutter)).Max(Vector2.One).Min(target);
        _panel.Position = (viewport - _panel.Size) * 0.5f;
        _visual.RefreshLayout();
    }

    private static Theme CreateTheme()
    {
        var font = (FontFile)SeaInkAssets.Theme.DefaultFont.Duplicate();
        font.MultichannelSignedDistanceField = true;
        var theme = new Theme { DefaultFont = font };
        var empty = new StyleBoxEmpty { ContentMarginLeft = 10f, ContentMarginRight = 10f };
        foreach (var style in ButtonStyles) theme.SetStylebox(style, "Button", empty);
        theme.SetColor("font_color", "Label", Paper);
        theme.SetColor("font_color", "Button", Paper);
        theme.SetColor("font_hover_color", "Button", Paper);
        theme.SetColor("font_focus_color", "Button", Paper);
        theme.SetColor("font_pressed_color", "Button", Paper);
        theme.SetColor("font_disabled_color", "Button", DisabledPaper);
        return theme;
    }
}
