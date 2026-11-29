using Godot;
using System;

public partial class AccessibilitySettingsPage : GridContainer, ISettingsPage
{
    public event Action Edited;
    internal event Action<UiPreferences> PreferencesChanged;
    internal UiPreferences Preferences { get; private set; } = UiPreferences.Defaults;

    private CheckButton _motion, _subtitles, _hints;
    private HSlider _opacity;
    private Label _opacityValue;
    private float _opacityMultiplier;

    public override void _Ready()
    {
        _motion = BindToggle("%Motion");
        _subtitles = BindToggle("%StableSubtitles");
        _hints = BindToggle("%ShowButtonHints");
        _opacityValue = GetNode<Label>("%OpacityValue");
        _opacity = GetNode<HSlider>("%InkOpacity");
        _opacity.MinValue = UiPreferences.MinInkOpacity;
        _opacity.MaxValue = UiPreferences.MaxInkOpacity;
        _opacity.Step = UiPreferences.InkOpacityStep;
        _opacity.Scrollable = false;
        _opacity.ValueChanged += AdjustOpacity;
    }

    public void Capture(ConfigFile state) => Preferences.Write(state);

    public void Edit(ConfigFile state)
    {
        var ui = UiPreferences.Read(state);
        _motion.SetPressedNoSignal(ui.Motion);
        _subtitles.SetPressedNoSignal(ui.StableSubtitles);
        _hints.SetPressedNoSignal(ui.ShowButtonHints);
        _opacity.SetValueNoSignal(ui.InkOpacity);
        ShowOpacity(ui.InkOpacity);
    }

    public void Write(ConfigFile state) => new UiPreferences(
        _motion.ButtonPressed, _subtitles.ButtonPressed, _opacityMultiplier, _hints.ButtonPressed).Write(state);

    public void Apply(ConfigFile state)
    {
        var preferences = UiPreferences.Read(state);
        if (Preferences == preferences) return;
        Preferences = preferences;
        PreferencesChanged?.Invoke(Preferences);
    }

    private CheckButton BindToggle(string path)
    {
        var toggle = GetNode<CheckButton>(path);
        toggle.Toggled += _ => Edited?.Invoke();
        return toggle;
    }

    private void AdjustOpacity(double value)
    {
        ShowOpacity((float)value);
        Edited?.Invoke();
    }

    private void ShowOpacity(float value)
    {
        _opacityMultiplier = value;
        _opacityValue.Text = UiText.Format("UI_SETTINGS_PERCENT", $"{value * 100:0.#}");
    }
}
