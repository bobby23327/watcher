using Godot;
using System;

public partial class AccessibilitySettingsPage : GridContainer, ISettingsPage
{
    private static readonly UiLanguage[] Languages = [UiLanguage.Chinese, UiLanguage.English];
    public event Action Edited;
    internal event Action<UiPreferences> PreferencesChanged;
    internal UiPreferences Preferences { get; private set; } = UiPreferences.Defaults;

    private CheckButton _motion, _subtitles, _hints, _reducedMotion, _centerPoint, _reduceFlashes;
    private CheckButton _captionSpeakers, _captionDirections, _essentialCaptions;
    private SettingsChoice _language;
    private RangeInput _opacity, _textScale, _verticalFov, _captionScale, _captionBackground;

    public override void _Ready()
    {
        _language = GetNode<SettingsChoice>("%Language");
        _language.ValueChanged += NotifyEdited;
        _motion = BindToggle("%Motion");
        _subtitles = BindToggle("%StableSubtitles");
        _hints = BindToggle("%ShowButtonHints");
        _reducedMotion = BindToggle("%ReducedMotion");
        _centerPoint = BindToggle("%CenterPoint");
        _reduceFlashes = BindToggle("%ReduceFlashes");
        _captionSpeakers = BindToggle("%CaptionSpeakers");
        _captionDirections = BindToggle("%CaptionDirections");
        _essentialCaptions = BindToggle("%EssentialCaptions");
        BindRanges();
    }

    private void BindRanges()
    {
        _opacity = BindRange("%InkOpacity", "%OpacityValue", UiPreferences.MinInkOpacity,
            UiPreferences.MaxInkOpacity, UiPreferences.InkOpacityStep, Percent);
        _textScale = BindRange("%TextScale", "%TextScaleValue", UiPreferences.DefaultTextScale,
            UiPreferences.MaxTextScale, UiPreferences.TextScaleStep, Percent);
        _verticalFov = BindRange("%VerticalFov", "%VerticalFovValue", CameraComfort.MinVerticalFov,
            CameraComfort.MaxVerticalFov, CameraComfort.VerticalFovStep, value => $"{value:0}°");
        _captionScale = BindRange("%CaptionScale", "%CaptionScaleValue", UiPreferences.DefaultTextScale,
            UiPreferences.MaxTextScale, UiPreferences.TextScaleStep, Percent);
        _captionBackground = BindRange("%CaptionBackground", "%CaptionBackgroundValue", 0, 1,
            CaptionPreferences.BackgroundOpacityStep, Percent);
    }

    public void Capture(ConfigFile state) => Preferences.Write(state);
    public void Validate(ConfigFile state) => _ = UiPreferences.Read(state);

    public void Edit(ConfigFile state)
    {
        var ui = UiPreferences.Read(state);
        _language.SetLocalizedOptions(Array.IndexOf(Languages, ui.Language), "UI_LANGUAGE_CHINESE", "UI_LANGUAGE_ENGLISH");
        _motion.SetPressedNoSignal(ui.Motion);
        _subtitles.SetPressedNoSignal(ui.StableSubtitles);
        _hints.SetPressedNoSignal(ui.ShowButtonHints);
        _reducedMotion.SetPressedNoSignal(ui.ReducedMotion);
        _centerPoint.SetPressedNoSignal(ui.CenterPoint);
        _reduceFlashes.SetPressedNoSignal(ui.ReduceFlashes);
        _opacity.Edit(ui.InkOpacity);
        _textScale.Edit(ui.TextScale);
        _verticalFov.Edit(ui.VerticalFov);
        _captionScale.Edit(ui.Captions.TextScale);
        _captionBackground.Edit(ui.Captions.BackgroundOpacity);
        _captionSpeakers.SetPressedNoSignal(ui.Captions.ShowSpeaker);
        _captionDirections.SetPressedNoSignal(ui.Captions.ShowDirection);
        _essentialCaptions.SetPressedNoSignal(ui.Captions.EssentialOnly);
    }

    public void Write(ConfigFile state)
    {
        var ui = new UiPreferences(_motion.ButtonPressed, _subtitles.ButtonPressed, _opacity.Value, _hints.ButtonPressed)
        {
            Language = Languages[_language.SelectedIndex],
            TextScale = _textScale.Value,
            VerticalFov = _verticalFov.Value,
            ReducedMotion = _reducedMotion.ButtonPressed,
            CenterPoint = _centerPoint.ButtonPressed,
            ReduceFlashes = _reduceFlashes.ButtonPressed,
            Captions = new(_captionScale.Value, _captionBackground.Value, _captionSpeakers.ButtonPressed,
                _captionDirections.ButtonPressed, _essentialCaptions.ButtonPressed),
        };
        ui.Write(state);
    }

    public void Apply(ConfigFile state)
    {
        var preferences = UiPreferences.Read(state);
        bool changed = Preferences != preferences;
        Preferences = preferences;
        UiText.ApplyLanguage(preferences.Language);
        if (changed) PreferencesChanged?.Invoke(preferences);
    }

    private CheckButton BindToggle(string path)
    {
        var toggle = GetNode<CheckButton>(path);
        toggle.Toggled += _ => NotifyEdited();
        return toggle;
    }

    private RangeInput BindRange(string path, string meterPath, double minimum, double maximum, double step,
        Func<double, string> format)
    {
        var slider = GetNode<HSlider>(path);
        slider.MinValue = minimum;
        slider.MaxValue = maximum;
        slider.Step = step;
        slider.Scrollable = false;
        var input = new RangeInput(slider, GetNode<Label>(meterPath), format);
        slider.ValueChanged += value => { input.Show(value); NotifyEdited(); };
        return input;
    }

    private void NotifyEdited() => Edited?.Invoke();
    private static string Percent(double value) => UiText.Format("UI_SETTINGS_PERCENT", $"{value * 100:0.#}");

    private sealed class RangeInput(HSlider slider, Label meter, Func<double, string> format)
    {
        internal float Value { get; private set; }

        internal void Show(double value)
        {
            Value = (float)value;
            meter.Text = format(value);
        }

        internal void Edit(float value)
        {
            slider.SetValueNoSignal(value);
            Show(value);
        }
    }
}
