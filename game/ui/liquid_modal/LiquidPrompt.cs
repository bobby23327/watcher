using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public enum LiquidRevealPhase { Dormant, Opening, Open, Closing }

internal enum LiquidPromptKind { DisplayTrial, SettingsBack, SettingsReset, ReturnToBerth, RestartVoyage, VoyageExit, KeeperRestore }
internal enum LiquidPromptSlot { Confirm, Cancel, Alternative }

internal readonly record struct LiquidPromptAction(string Label, Action Run, bool KeepOpen = false);

internal readonly record struct LiquidPromptContent(string Title, string Message, LiquidPromptAction Confirm,
    LiquidPromptAction Cancel = default, LiquidPromptAction Alternative = default,
    LiquidPromptSlot InitialFocus = LiquidPromptSlot.Confirm);

/// <summary>
/// Production modal dialog presenter backed by the Frostpunk procedural ink engine.
/// Uses locked modal parameters (1.35s easeOutQuart open, 0.65s easeInQuart close,
/// turbulence=1.70, flowSpeed=0.60, bleedRadius=76, splatter=0.85), staggered content reveal
/// at progress >= 0.45 / t >= 0.14, 0.55s radial TriggerBurst on confirmation, and semantic themes.
/// </summary>
internal sealed partial class LiquidPrompt : CanvasLayer
{
    private const int ModalLayer = 30;
    private const float MaxWidth = 720f;
    private const float BaseHeight = 336f;
    private const float LargeTextHeight = 406f;
    private const float ViewportGutter = 64f;
    private const float PanelPadX = 44f;
    private const float PanelPadY = 34f;
    private static readonly StringName[] Navigation = ["ui_accept", "ui_focus_next", "ui_focus_prev",
        "ui_left", "ui_right", "ui_up", "ui_down"];
    private static readonly string[] VoyageTextKeys = ["UI_RECOVERY", "UI_RECOVERY_EXPLAIN", "UI_CONFIRM_RETURN",
        "UI_RESTART_VOYAGE", "UI_RESTART_VOYAGE_EXPLAIN", "UI_CONFIRM_RESTART",
        "UI_CANCEL", "UI_SAVE_AND_EXIT", "UI_RETRY_VOYAGE_SAVE", "UI_EXIT_WITHOUT_SAVING", "UI_VOYAGE_SAVE_WAIT",
        "UI_VOYAGE_SAVE_WAITING", "UI_VOYAGE_SAVE_FAILED", "UI_VOYAGE_SAVE_FUTURE", "UI_VOYAGE_SAVE_OVERSIZED",
        "UI_SAVE_CARDS_EMPTY", "UI_VOYAGE_LOADING_LANDING", "UI_VOYAGE_BERTH_BLOCKED", "UI_RETRY_LANDING"];

    private InkModalController _ink;
    private ColorRect _shield;
    private Control _panel;
    private MarginContainer _content;
    private Label _title, _message;
    private HSeparator _rule;
    private Button[] _choices = [];
    private bool[] _choiceAvailable = [];
    private NodePath[,] _choicePaths;
    private Control _priorFocus;
    private LiquidPromptContent _contentData;
    private LiquidPromptKind? _lastKind;
    private InkThemePreset _activeTheme = InkThemePreset.Abyssal;
    private InkQualityTier _quality = InkQualityTier.Balanced;
    private UiPreferences _preferences = UiPreferences.Defaults;
    private Vector2 _wind;
    private float _gale;
    private bool _interactive;
    private CancellationTokenSource _glyphCancellation;
    private Task _glyphPreparation;

    internal LiquidPromptKind? Kind { get; private set; }
    internal InkModalController Controller => _ink;
    internal InkThemePreset ActiveTheme => _activeTheme;
    internal LiquidRevealPhase Phase => (_ink?.Phase ?? InkModalPhase.Dormant) switch
    {
        InkModalPhase.Dormant => LiquidRevealPhase.Dormant,
        InkModalPhase.Opening => LiquidRevealPhase.Opening,
        InkModalPhase.Open => LiquidRevealPhase.Open,
        InkModalPhase.Closing => LiquidRevealPhase.Closing,
        _ => LiquidRevealPhase.Dormant,
    };
    internal bool IsInteractive => Kind.HasValue && _interactive;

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

    internal static InkThemePreset ThemeFor(LiquidPromptKind kind) => kind switch
    {
        LiquidPromptKind.KeeperRestore or LiquidPromptKind.VoyageExit or LiquidPromptKind.SettingsReset
            or LiquidPromptKind.RestartVoyage => InkThemePreset.Crimson,
        _ => InkThemePreset.Abyssal,
    };

    internal void Present(LiquidPromptKind kind, LiquidPromptContent content, Control opener = null)
    {
        ArgumentNullException.ThrowIfNull(content.Confirm.Run);
        if (Kind.HasValue) throw new InvalidOperationException($"Close the {Kind} prompt before opening {kind}.");
        EnsureVisuals();
        if (_lastKind != kind && Phase == LiquidRevealPhase.Closing) _ink.ResetImmediate();
        _lastKind = kind;
        Kind = kind;
        _activeTheme = ThemeFor(kind);
        CaptureFocus();
        SetContent(content);
        ApplyThemeStyling(_activeTheme);
        _shield.Show();
        _panel.Show();
        FitPanel();
        SetInteraction(false);
        _ink.OpenModal(_panel, new InkOpenOptions(Theme: _activeTheme, OnRevealed: OnContentRevealed));
    }

    internal void SetMessage(string message)
    {
        if (_message != null && _message.Text != message) _message.Text = message;
    }

    internal void SetConfirmAvailable(bool available)
    {
        if (_choices.Length == 0) return;
        _choiceAvailable[(int)LiquidPromptSlot.Confirm] = available;
        RefreshChoices();
    }

    internal Button ButtonFor(LiquidPromptSlot slot)
    {
        EnsureVisuals();
        return _choices[(int)slot];
    }

    internal void Dismiss() => DismissInternal();

    internal void ResetImmediate()
    {
        Kind = null;
        _contentData = default;
        SetInteraction(false);
        _shield?.Hide();
        _panel?.Hide();
        _ink?.ResetImmediate();
        RestoreFocus();
    }

    private void DismissInternal()
    {
        if (!Kind.HasValue) return;
        Kind = null;
        _contentData = default;
        SetInteraction(false);
        _shield.Hide();
        RestoreFocus();
        if (_preferences.AnimateInterface)
        {
            _ink.CloseModal(onClosed: OnInkClosed);
        }
        else
        {
            _ink.ResetImmediate();
            _panel.Hide();
        }
    }

    internal bool HandleInput(InputEvent input)
    {
        if (!Kind.HasValue) return false;
        if (input.IsActionPressed("ui_cancel")
            || input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape }
            || input is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start })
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
        if (!Kind.HasValue || (requireInteraction && (!IsInteractive || !CanSelect(slot)))) return;
        var action = slot switch
        {
            LiquidPromptSlot.Confirm => _contentData.Confirm,
            LiquidPromptSlot.Cancel => _contentData.Cancel,
            LiquidPromptSlot.Alternative => _contentData.Alternative,
            _ => throw new ArgumentOutOfRangeException(nameof(slot)),
        };
        if (action.Run == null) return;
        if (!action.KeepOpen) DismissInternal();
        action.Run();
    }

    internal void Apply(UiPreferences preferences)
    {
        _preferences = preferences;
        if (_ink == null) return;
        ApplyAppearance();
        FitPanel();
    }

    internal void SetQuality(InkQualityTier quality)
    {
        _quality = quality;
        _ink?.SetQuality(quality);
    }

    internal void SetWeather(Vector2 wind, float gale, float sag)
    {
        (_wind, _gale) = (wind, gale);
        _ink?.SetWind(_wind, _gale);
    }

    internal Task PrepareGlyphs()
    {
        if (_glyphPreparation != null) return _glyphPreparation;
        EnsureVisuals();
        (FontFile Font, int[] Sizes)[] targets =
        [
            (InkUiTheme.DisplayLatinFont, [32, 20]),
            (InkUiTheme.DisplayCjkFont, [32]),
            (InkUiTheme.BodyLatinFont, [21]),
            (InkUiTheme.BodyCjkFont, [21]),
            (InkUiTheme.MediumCjkFont, [20, 32]),
        ];
        var characters = new HashSet<char>("0123456789");
        foreach (var language in Enum.GetValues<UiLanguage>())
        {
            var translations = TranslationServer.FindTranslations(UiText.LocaleCode(language), exact: true);
            if (translations.Count == 0)
                throw new InvalidOperationException($"The {language} UI translation is unavailable.");
            foreach (var translation in translations)
            {
                foreach (var key in VoyageTextKeys) characters.UnionWith(translation.GetMessage(key).ToString());
            }
            foreach (var copy in SettingsPanel.PromptCopy(language)) characters.UnionWith(copy);
        }
        _glyphCancellation = new();
        var closing = _glyphCancellation.Token;
        return _glyphPreparation = Task.Run(() => RenderGlyphs(targets, characters, closing));
    }

    private static void RenderGlyphs((FontFile Font, int[] Sizes)[] targets, HashSet<char> characters, CancellationToken closing)
    {
        const int fontCache = 0;
        const int defaultVariation = 0;
        foreach (var (font, sizes) in targets)
        foreach (int pixelSize in sizes)
        {
            var size = new Vector2I(pixelSize, 0);
            foreach (char character in characters)
            {
                if (closing.IsCancellationRequested) return;
                int glyph = font.GetGlyphIndex(pixelSize, character, defaultVariation);
                if (glyph != 0) font.RenderGlyph(fontCache, size, glyph);
            }
        }
    }

    internal void PreparePipelines()
    {
        EnsureVisuals();
        _title.Text = UiText.Label("UI_RECOVERY");
        _message.Text = UiText.Label("UI_RECOVERY_EXPLAIN");
        _choices[(int)LiquidPromptSlot.Confirm].Text = UiText.Label("UI_CONFIRM_RETURN");
        _choices[(int)LiquidPromptSlot.Cancel].Text = UiText.Label("UI_CANCEL");
        _choices[(int)LiquidPromptSlot.Alternative].Text = UiText.Label("UI_EXIT_WITHOUT_SAVING");
        _panel.Show();
        _ink.OpenModal(_panel, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
    }

    internal void FinishPipelinePreparation()
    {
        _ink?.ResetImmediate();
        _panel?.Hide();
    }

    private void OnContentRevealed()
    {
        if (!Kind.HasValue) return;
        SetInteraction(true);
    }

    private void OnInkClosed()
    {
        if (!Kind.HasValue && IsInstanceValid(_panel)) _panel.Hide();
    }

    private void SetContent(LiquidPromptContent content)
    {
        _contentData = content;
        _title.Text = content.Title;
        _message.Text = content.Message;
        BindAction(LiquidPromptSlot.Confirm, content.Confirm);
        BindAction(LiquidPromptSlot.Cancel, content.Cancel);
        BindAction(LiquidPromptSlot.Alternative, content.Alternative);
        RefreshChoices();
    }

    private void BindAction(LiquidPromptSlot slot, LiquidPromptAction action)
    {
        int index = (int)slot;
        var button = _choices[index];
        button.Text = action.Label ?? string.Empty;
        button.Visible = action.Run != null;
        _choiceAvailable[index] = button.Visible;
    }

    private bool CanSelect(LiquidPromptSlot slot)
    {
        int index = (int)slot;
        return index >= 0 && index < _choices.Length && _choices[index].Visible && _choiceAvailable[index];
    }

    private void SetInteraction(bool enabled)
    {
        _interactive = enabled;
        RefreshChoices();
        if (IsInstanceValid(_panel))
            _panel.MouseFilter = enabled ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
    }

    private void RefreshChoices()
    {
        if (_choices.Length == 0) return;
        if (_interactive) BindFocusLoop();
        for (int index = 0; index < _choices.Length; index++)
        {
            bool enabled = _interactive && _choices[index].Visible && _choiceAvailable[index];
            if (!enabled && _choices[index].HasFocus()) _choices[index].ReleaseFocus();
            _choices[index].Disabled = !enabled;
            _choices[index].FocusMode = enabled ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
        }
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (_interactive && (focus == null || !_panel.IsAncestorOf(focus))) FocusInitialChoice();
    }

    private void FocusInitialChoice()
    {
        var preferred = _contentData.InitialFocus;
        if (CanSelect(preferred))
        {
            _choices[(int)preferred].GrabFocus();
            return;
        }
        for (int index = 0; index < _choices.Length; index++)
        {
            if (!_choices[index].Visible || !_choiceAvailable[index]) continue;
            _choices[index].GrabFocus();
            return;
        }
    }

    private void BindFocusLoop()
    {
        int first = -1, previous = -1;
        for (int index = 0; index < _choices.Length; index++)
        {
            if (!_choices[index].Visible || !_choiceAvailable[index]) continue;
            if (first < 0) first = index;
            if (previous >= 0) LinkFocus(previous, index);
            previous = index;
        }
        if (previous >= 0) LinkFocus(previous, first);
    }

    private void LinkFocus(int from, int to)
    {
        var previous = _choices[from];
        var next = _choices[to];
        previous.FocusNext = previous.FocusNeighborRight = previous.FocusNeighborBottom = _choicePaths[from, to];
        next.FocusPrevious = next.FocusNeighborLeft = next.FocusNeighborTop = _choicePaths[to, from];
    }

    private void CaptureFocus()
    {
        _priorFocus = GetViewport()?.GuiGetFocusOwner();
        _priorFocus?.ReleaseFocus();
    }

    private void RestoreFocus()
    {
        var prior = _priorFocus;
        _priorFocus = null;
        if (IsInstanceValid(prior) && prior.IsVisibleInTree()) prior.GrabFocus();
    }

    private void EnsureVisuals()
    {
        if (_ink != null) return;
        _shield = new ColorRect
        {
            Name = "InputShield",
            Color = new Color(0.01f, 0.025f, 0.038f, 0.36f),
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseForcePassScrollEvents = false,
        };
        AddChild(_shield);
        _shield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _ink = new InkModalController { Name = "InkModal" };
        AddChild(_ink);

        _panel = new Control
        {
            Name = "Panel",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Theme = InkUiTheme.BaseTheme,
        };
        AddChild(_panel);

        BuildContent();
        _ink.Configure(InkModalConfig.ModalDefault, _content, animateContentOffset: true);
        _ink.SetQuality(_quality);
        _ink.SetWind(_wind, _gale);
        ApplyAppearance();
        FitPanel();
    }

    private void BuildContent()
    {
        _panel.Size = new Vector2(MaxWidth, BaseHeight);
        _content = new MarginContainer
        {
            Name = "Content",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _content.AddThemeConstantOverride("margin_left", (int)PanelPadX);
        _content.AddThemeConstantOverride("margin_right", (int)PanelPadX);
        _content.AddThemeConstantOverride("margin_top", (int)PanelPadY);
        _content.AddThemeConstantOverride("margin_bottom", (int)PanelPadY);
        _panel.AddChild(_content);
        _content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _content.MinimumSizeChanged += FitPanel;

        var layout = new VBoxContainer
        {
            Name = "Layout",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layout.AddThemeConstantOverride("separation", 18);
        _content.AddChild(layout);

        float initialContentWidth = MaxWidth - PanelPadX * 2f;
        _title = new Label
        {
            Name = "Title",
            ThemeTypeVariation = "SeaInkLogbookTitle",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CustomMinimumSize = new Vector2(initialContentWidth, 0f),
            Size = new Vector2(initialContentWidth, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layout.AddChild(_title);

        _rule = new HSeparator { Name = "Rule", MouseFilter = Control.MouseFilterEnum.Ignore };
        layout.AddChild(_rule);

        _message = new Label
        {
            Name = "Message",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(initialContentWidth, 0f),
            Size = new Vector2(initialContentWidth, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layout.AddChild(_message);

        var actions = new HFlowContainer
        {
            Name = "Choices",
            Alignment = FlowContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        actions.AddThemeConstantOverride("h_separation", 16);
        actions.AddThemeConstantOverride("v_separation", 10);
        layout.AddChild(actions);

        _choices =
        [
            AddChoice(actions, LiquidPromptSlot.Confirm),
            AddChoice(actions, LiquidPromptSlot.Cancel),
            AddChoice(actions, LiquidPromptSlot.Alternative),
        ];
        _choiceAvailable = new bool[_choices.Length];
        _choicePaths = new NodePath[_choices.Length, _choices.Length];
        for (int from = 0; from < _choices.Length; from++)
        for (int to = 0; to < _choices.Length; to++)
            _choicePaths[from, to] = _choices[from].GetPathTo(_choices[to]);
    }

    private Button AddChoice(HFlowContainer parent, LiquidPromptSlot slot)
    {
        var button = new Button
        {
            Name = slot.ToString(),
            CustomMinimumSize = new Vector2(148f, 46f),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        parent.AddChild(button);
        button.Pressed += () => Run(slot);
        return button;
    }

    private void ApplyThemeStyling(InkThemePreset preset)
    {
        var p = InkThemePalette.For(preset);
        _title.AddThemeColorOverride("font_color", preset == InkThemePreset.Crimson ? p.AccentBright.Lerp(InkUiTheme.EnamelWhite, 0.35f) : InkUiTheme.EnamelWhite);
        _message.AddThemeColorOverride("font_color", p.TextPrimary);
        var ruleStyle = new StyleBoxFlat { BgColor = p.BorderFocused with { A = 0.55f }, ContentMarginTop = 1f, ContentMarginBottom = 1f };
        _rule.AddThemeStyleboxOverride("separator", ruleStyle);
        InkUiTheme.ApplyButtonPalette(_choices[(int)LiquidPromptSlot.Confirm], preset, primary: true);
        InkUiTheme.ApplyButtonPalette(_choices[(int)LiquidPromptSlot.Cancel], preset, primary: false);
        InkUiTheme.ApplyButtonPalette(_choices[(int)LiquidPromptSlot.Alternative], preset, primary: false);
    }

    private void ApplyAppearance()
    {
        _ink.SetAppearance(_preferences.InkOpacity, !_preferences.AnimateInterface, _preferences.ReduceFlashes);
        _title.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(32));
        _message.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(21));
        foreach (var button in _choices)
            button.AddThemeFontSizeOverride("font_size", _preferences.ScaleFontSize(20));
    }

    private void FitPanel()
    {
        if (_ink == null || _panel == null) return;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        Vector2 maxBounds = (viewport - new Vector2(ViewportGutter * 2f, ViewportGutter * 2f)).Max(Vector2.One);
        float width = Mathf.Min(MaxWidth, maxBounds.X);
        float contentWidth = Mathf.Max(120f, width - PanelPadX * 2f);
        if (_title != null && !Mathf.IsEqualApprox(_title.CustomMinimumSize.X, contentWidth))
            _title.CustomMinimumSize = new Vector2(contentWidth, 0f);
        if (_message != null && !Mathf.IsEqualApprox(_message.CustomMinimumSize.X, contentWidth))
            _message.CustomMinimumSize = new Vector2(contentWidth, 0f);
        float baseHeight = Mathf.Lerp(BaseHeight, LargeTextHeight,
            Mathf.InverseLerp(UiPreferences.DefaultTextScale, UiPreferences.MaxTextScale, _preferences.TextScale));
        if (!Mathf.IsEqualApprox(_panel.Size.X, width))
            _panel.Size = new Vector2(width, Mathf.Max(_panel.Size.Y, baseHeight));
        float neededHeight = _content != null ? _content.GetCombinedMinimumSize().Y : baseHeight;
        Vector2 targetSize = new(width, Mathf.Min(Mathf.Max(baseHeight, neededHeight), maxBounds.Y));
        if (!_panel.Size.IsEqualApprox(targetSize)) _panel.Size = targetSize;
        Vector2 targetPos = (viewport - _panel.Size) * 0.5f;
        if (!_panel.Position.IsEqualApprox(targetPos)) _panel.Position = targetPos;
        if (_ink.Phase == InkModalPhase.Dormant) _ink.RefreshContentRestPosition();
    }
}
