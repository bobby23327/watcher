using Godot;
using System;

public partial class ControlsSettingsPage : GridContainer, ISettingsPage
{
    // Literal text until the shared ui_text table gains UI_SETTINGS_HOOK_MODE_* keys.
    private static readonly string[] HookModeLabels = ["按住选择", "点选自动"];
    private static readonly ChestHookControlMode[] HookModes = [ChestHookControlMode.HoldToSelect, ChestHookControlMode.PointAndClick];
    public event Action Edited;
    internal event Action<ControlPreferences> PreferencesChanged;
    internal ControlPreferences Preferences { get; private set; } = ControlPreferences.Defaults;

    private SettingsChoice _hookMode;

    public override void _Ready()
    {
        _hookMode = GetNode<SettingsChoice>("%HookMode");
        _hookMode.ValueChanged += () => Edited?.Invoke();
    }

    public void Capture(ConfigFile state) => Preferences.Write(state);

    public void Edit(ConfigFile state) =>
        _hookMode.SetOptions(HookModeLabels, Array.IndexOf(HookModes, ControlPreferences.Read(state).HookMode));

    public void Write(ConfigFile state) => new ControlPreferences(HookModes[_hookMode.SelectedIndex]).Write(state);

    public void Apply(ConfigFile state)
    {
        var preferences = ControlPreferences.Read(state);
        if (Preferences == preferences) return;
        Preferences = preferences;
        PreferencesChanged?.Invoke(Preferences);
    }
}
