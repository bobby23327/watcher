using Godot;
using System;
using System.IO;

public partial class StartupSetup : MarginContainer
{
    [Signal] public delegate void CompletedEventHandler();

    internal const string BypassMetadata = "skip_first_run_for_test";
    private const string UiSection = "ui", AudioSection = "audio";
    private const string LanguageKey = "locale", CaptionsKey = "captions", TextScaleKey = "text_scale";
    private const string ReducedMotionKey = "reduced_motion", CompletedKey = "first_run_completed";
    private const string EssentialCaptionsKey = "essential_captions_only";
    private const float DefaultTextScale = UiPreferences.DefaultTextScale, MaxTextScale = UiPreferences.MaxTextScale,
        TextScaleStep = UiPreferences.TextScaleStep;
    private const string FontSize = "font_size", TitleType = "StartupTitle";
    private readonly record struct Options(UiLanguage Language, bool Captions, float TextScale, bool ReducedMotion);

    public string ConfigPath { get; set; } = "user://settings.cfg";
    private bool _showNativeStatus;
    private InkModalController _ink;
    private Control _card, _padding;
    private OptionButton _language;
    private CheckButton _captions, _motion;
    private HSlider _textScale;
    private Label _scaleValue, _saveFailure;
    private Button _continueButton;
    private Theme _theme;
    private int _baseSize, _titleSize;
    private Options _initial;
    private float _selectedTextScale;
    private bool _preserveBackup;

    public override void _Ready()
    {
        _card = GetNode<Control>("%Card");
        _padding = GetNode<Control>("%Padding");
        ApplyUnifiedTheme();

        _language = GetNode<OptionButton>("%Language");
        _language.AddItem(UiText.Label("UI_LANGUAGE_CHINESE"), (int)UiLanguage.Chinese);
        _language.AddItem(UiText.Label("UI_LANGUAGE_ENGLISH"), (int)UiLanguage.English);
        _language.ItemSelected += _ => PreviewSelections();
        _captions = GetNode<CheckButton>("%SoundCaptions");
        _motion = GetNode<CheckButton>("%ReducedMotion");
        _motion.Toggled += _ => PreviewSelections();
        _textScale = GetNode<HSlider>("%TextScale");
        _textScale.MinValue = DefaultTextScale;
        _textScale.MaxValue = MaxTextScale;
        _textScale.Step = TextScaleStep;
        _textScale.ValueChanged += PreviewTextScale;
        _scaleValue = GetNode<Label>("%TextScaleValue");
        _saveFailure = GetNode<Label>("%SaveFailure");
        _continueButton = GetNode<Button>("%Continue");
        InkUiTheme.ApplyButtonPalette(_continueButton, InkThemePreset.Abyssal, primary: true);
        _continueButton.Pressed += Continue;
        GetNode<Button>("%Skip").Pressed += Skip;

        _ink = GetNode<InkModalController>("%StartupCardInk");
        _ink.Configure(InkModalConfig.FloatingPanel, _padding, animateContentOffset: false);
    }

    private void ApplyUnifiedTheme()
    {
        var backdrop = GetParent<Control>();
        _theme = (Theme)InkUiTheme.BaseTheme.Duplicate();
        _theme.SetTypeVariation(TitleType, "Label");
        _theme.SetFontSize(FontSize, TitleType, 34);
        _theme.SetColor("font_color", TitleType, Colors.White);
        backdrop.Theme = _theme;
        _baseSize = _theme.DefaultFontSize;
        _titleSize = _theme.GetFontSize(FontSize, TitleType);
    }

    public bool Begin(bool bypass)
    {
        if (bypass) return false;
        var (options, complete) = LoadOptions();
        _initial = options;
        ApplyAppearance(options);
        if (complete) return false;
        _language.Select(_language.GetItemIndex((int)options.Language));
        _captions.SetPressedNoSignal(options.Captions);
        _motion.SetPressedNoSignal(options.ReducedMotion);
        _textScale.SetValueNoSignal(options.TextScale);
        _selectedTextScale = options.TextScale;
        Show();
        _ink.SetAppearance(1f, options.ReducedMotion, false);
        _ink.OpenModal(_card, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        _language.GrabFocus();
        return true;
    }

    public bool UseNativeStatus(bool formalPatrol)
    {
        _showNativeStatus = formalPatrol && StartupNativeStatus.IsActive;
        if (!formalPatrol) StartupNativeStatus.Finish();
        return _showNativeStatus;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!IsVisibleInTree() || !input.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        Skip();
    }

    private (Options Options, bool Completed) LoadOptions()
    {
        using var config = SettingsStorage.Load(ConfigPath, out _preserveBackup);
        try { return Read(config); }
        catch (InvalidDataException failure) { GD.PushWarning(failure.Message); }
        _preserveBackup = true;
        using var backup = SettingsStorage.LoadBackup(ConfigPath);
        try { return Read(backup); }
        catch (InvalidDataException failure) { GD.PushWarning(failure.Message); }
        return (Defaults(), false);
    }

    private static Options Defaults() => new(OS.GetLocaleLanguage() == "zh" ? UiLanguage.Chinese : UiLanguage.English,
        AudioPreferences.Defaults.Captions, DefaultTextScale, false);

    private static (Options Options, bool Completed) Read(ConfigFile config)
    {
        var defaults = Defaults();
        string locale = ReadValue(config, UiSection, LanguageKey, UiText.LocaleCode(defaults.Language)).AsString();
        var language = ReadLanguage(locale);
        var scale = ReadValue(config, UiSection, TextScaleKey, defaults.TextScale).AsDouble();
        if (!double.IsFinite(scale) || scale is < DefaultTextScale or > MaxTextScale)
            throw new InvalidDataException($"Invalid interface text scale {scale} in player settings.");
        bool captions = ReadValue(config, AudioSection, CaptionsKey, defaults.Captions).AsBool();
        bool motion = ReadValue(config, UiSection, ReducedMotionKey, defaults.ReducedMotion).AsBool();
        bool complete = ReadValue(config, UiSection, CompletedKey, false).AsBool();
        return (new(language, captions, (float)scale, motion), complete);
    }

    private static UiLanguage ReadLanguage(string locale)
    {
        try { return UiText.ParseLocale(locale); }
        catch (ArgumentOutOfRangeException failure)
        {
            throw new InvalidDataException($"Invalid interface locale '{locale}' in player settings.", failure);
        }
    }

    private static Variant ReadValue(ConfigFile config, string section, string key, Variant fallback)
    {
        var value = config.GetValue(section, key, fallback);
        if (value.VariantType == fallback.VariantType ||
            (fallback.VariantType == Variant.Type.Float && value.VariantType == Variant.Type.Int)) return value;
        throw new InvalidDataException($"Invalid value type at {section}/{key} in player settings.");
    }

    private void PreviewSelections() => ApplyAppearance(CurrentOptions());

    private void PreviewTextScale(double scale)
    {
        _selectedTextScale = (float)scale;
        PreviewSelections();
    }

    private Options CurrentOptions() => new((UiLanguage)_language.GetSelectedId(), _captions.ButtonPressed,
        _selectedTextScale, _motion.ButtonPressed);

    private void ApplyAppearance(Options options)
    {
        UiText.ApplyLanguage(options.Language);
        if (_showNativeStatus) StartupNativeStatus.SetAppearance(options.Language, options.TextScale);
        _theme.DefaultFontSize = Mathf.RoundToInt(options.TextScale * _baseSize);
        _theme.SetFontSize(FontSize, TitleType, Mathf.RoundToInt(options.TextScale * _titleSize));
        _scaleValue.Text = UiText.Format("UI_SETTINGS_PERCENT", Mathf.RoundToInt(options.TextScale * 100f));
        _language.AccessibilityName = UiText.Label("UI_SETTINGS_UI_LANGUAGE");
        _textScale.AccessibilityName = UiText.Label("UI_SETTINGS_TEXT_SIZE");
        _ink?.SetAppearance(1f, options.ReducedMotion, false);
    }

    private void Continue()
    {
        var options = CurrentOptions();
        if (Save(options)) End(options, burst: true);
        else _saveFailure.Show();
    }

    private void Skip()
    {
        Save(_initial);
        End(_initial, burst: false);
    }

    private bool Save(Options options)
    {
        try
        {
            using var config = _preserveBackup ? SettingsStorage.LoadBackup(ConfigPath) : SettingsStorage.Load(ConfigPath);
            config.SetValue(UiSection, LanguageKey, UiText.LocaleCode(options.Language));
            config.SetValue(UiSection, TextScaleKey, options.TextScale);
            config.SetValue(UiSection, ReducedMotionKey, options.ReducedMotion);
            config.SetValue(AudioSection, CaptionsKey, options.Captions);
            if (options.Captions && !config.HasSectionKey(UiSection, EssentialCaptionsKey))
                config.SetValue(UiSection, EssentialCaptionsKey, true);
            config.SetValue(UiSection, CompletedKey, true);
            SettingsStorage.Save(ConfigPath, config, _preserveBackup);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning(failure.Message);
            return false;
        }
    }

    private void End(Options options, bool burst)
    {
        ApplyAppearance(options);
        Hide();
        if (burst && !options.ReducedMotion)
        {
            _ink?.TriggerBurst();
            _ink?.CloseModal(waitForBurstBloom: true);
        }
        else if (!options.ReducedMotion)
        {
            _ink?.CloseModal();
        }
        else
        {
            _ink?.ResetImmediate();
        }
        EmitSignal(SignalName.Completed);
    }
}
