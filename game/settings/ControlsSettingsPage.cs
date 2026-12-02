using Godot;
using System;
using System.Collections.Generic;

public partial class ControlsSettingsPage : VBoxContainer, ISettingsPage, ISettingsInput
{
    bool ISettingsInput.HandleBack() => HandleBack();
    bool ISettingsInput.HandleInput(InputEvent input) => HandleInput(input);

    private static readonly ChestHookControlMode[] HookModes =
        [ChestHookControlMode.HoldToSelect, ChestHookControlMode.PointAndClick];

    public event Action Edited;
    internal event Action<ControlPreferences> PreferencesChanged;
    internal ControlPreferences Preferences { get; private set; } = ControlPreferences.Defaults;

    private readonly List<Action> _translateControls = [];
    private SettingsChoice _hookMode;
    private HSlider _mouseSensitivity, _padSensitivity, _lookDeadzone, _movementDeadzone;
    private CheckButton _invertMouse, _invertPad;
    private ControlBindings _bindings;
    private bool _editing;

    public override void _Ready()
    {
        var aim = GetNode<GridContainer>("%Aim");
        _hookMode = GetNode<SettingsChoice>("%HookMode");
        Localize(() =>
        {
            var name = ControlText.Local("胸前挂钩", "Chest hooks");
            GetNode<Label>("%HookModeLabel").Text = name;
            _hookMode.AccessibilityName = name;
        });
        _hookMode.ValueChanged += NotifyEdit;
        BuildAimControls(aim);
        BuildBindingRows();
        _bindings = ControlBindings.Capture();
        UpdatePreferenceWidgets(Preferences);
        UpdateBindingLabels();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationTranslationChanged || _bindings == null) return;
        FinishCapture(restoreFocus: false);
        foreach (var translate in _translateControls) translate();
        SetHookModeOptions(_hookMode.SelectedIndex);
        UpdateBindingLabels();
    }

    private void Localize(Action translate)
    {
        _translateControls.Add(translate);
        translate();
    }

    private void BuildAimControls(GridContainer aim)
    {
        _mouseSensitivity = AddSlider(aim, () => ControlText.Local("鼠标视角灵敏度", "Mouse look sensitivity"),
            ControlPreferences.MinSensitivity, ControlPreferences.MaxSensitivity, ControlPreferences.SensitivityStep);
        _invertMouse = AddToggle(aim, () => ControlText.Local("反转鼠标垂直视角", "Invert mouse Y"));
        _padSensitivity = AddSlider(aim, () => ControlText.Local("手柄视角灵敏度", "Gamepad look sensitivity"),
            ControlPreferences.MinSensitivity, ControlPreferences.MaxSensitivity, ControlPreferences.SensitivityStep);
        _invertPad = AddToggle(aim, () => ControlText.Local("反转手柄垂直视角", "Invert gamepad Y"));
        _lookDeadzone = AddSlider(aim, () => ControlText.Local("视角摇杆死区", "Look stick deadzone"),
            0, ControlPreferences.MaxDeadzone, ControlPreferences.DeadzoneStep);
        _movementDeadzone = AddSlider(aim, () => ControlText.Local("移动摇杆死区", "Move stick deadzone"),
            0, ControlPreferences.MaxDeadzone, ControlPreferences.DeadzoneStep);
    }

    private HSlider AddSlider(GridContainer grid, Func<string> title, float minimum, float maximum, float step)
    {
        var label = new Label();
        grid.AddChild(label);
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var slider = new HSlider
        {
            MinValue = minimum, MaxValue = maximum, Step = step, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(MinimumSliderWidth, 0),
        };
        var value = new Label { ThemeTypeVariation = "SeaInkTelemetry", HorizontalAlignment = HorizontalAlignment.Right };
        Localize(() => slider.AccessibilityName = label.Text = title());
        slider.ValueChanged += current =>
        {
            value.Text = current.ToString("P0");
            NotifyEdit();
        };
        value.Text = slider.Value.ToString("P0");
        grid.AddChild(row);
        row.AddChild(slider);
        row.AddChild(value);
        return slider;
    }

    private CheckButton AddToggle(GridContainer grid, Func<string> title)
    {
        var label = new Label();
        grid.AddChild(label);
        var toggle = new CheckButton();
        Localize(() => toggle.AccessibilityName = label.Text = title());
        toggle.Toggled += _ => NotifyEdit();
        grid.AddChild(toggle);
        return toggle;
    }

    private void NotifyEdit()
    {
        if (!_editing) Edited?.Invoke();
    }

    public void Capture(ConfigFile state)
    {
        Preferences.Write(state);
        ControlBindings.Capture().Write(state);
    }

    public void Edit(ConfigFile state)
    {
        var preferences = ControlPreferences.Read(state);
        var bindings = ControlBindings.Read(state);
        FinishCapture(restoreFocus: false);
        _bindings = bindings;
        UpdatePreferenceWidgets(preferences);
        UpdateBindingLabels();
    }

    public void Write(ConfigFile state)
    {
        var preferences = new ControlPreferences(HookModes[_hookMode.SelectedIndex])
        {
            MouseSensitivity = (float)_mouseSensitivity.Value,
            PadSensitivity = (float)_padSensitivity.Value,
            InvertMouseY = _invertMouse.ButtonPressed,
            InvertPadY = _invertPad.ButtonPressed,
            PadLookDeadzone = (float)_lookDeadzone.Value,
            PadMovementDeadzone = (float)_movementDeadzone.Value,
        };
        preferences.Write(state);
        _bindings.Write(state);
    }

    public void Validate(ConfigFile state)
    {
        ControlPreferences.Read(state);
        ControlBindings.Read(state);
    }

    public void Apply(ConfigFile state)
    {
        var preferences = ControlPreferences.Read(state);
        bool bindingsChanged = ControlBindingRuntime.Apply(ControlBindings.Read(state));
        if (Preferences == preferences && !bindingsChanged) return;
        Preferences = preferences;
        PreferencesChanged?.Invoke(Preferences);
    }

    private void SetHookModeOptions(int index) => _hookMode.SetOptions(
        [ControlText.Local("按住选择", "Hold to select"), ControlText.Local("点选自动", "Point and click")], index);

    private void UpdatePreferenceWidgets(ControlPreferences preferences)
    {
        _editing = true;
        try
        {
            SetHookModeOptions(Array.IndexOf(HookModes, preferences.HookMode));
            _mouseSensitivity.Value = preferences.MouseSensitivity;
            _padSensitivity.Value = preferences.PadSensitivity;
            _invertMouse.SetPressedNoSignal(preferences.InvertMouseY);
            _invertPad.SetPressedNoSignal(preferences.InvertPadY);
            _lookDeadzone.Value = preferences.PadLookDeadzone;
            _movementDeadzone.Value = preferences.PadMovementDeadzone;
        }
        finally { _editing = false; }
    }
}
