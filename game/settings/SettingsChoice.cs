using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class SettingsChoice : HBoxContainer
{
    [Export] public bool UseStepper { get; set; }

    private const float TargetHeight = 36f;
    private readonly List<Button> _buttons = [];
    private string[] _options = [];
    private Label _value;
    private Button _previous, _next;
    private bool _disabled;
    private bool _etchedSelection;

    internal event Action ValueChanged;
    internal int SelectedIndex { get; private set; }
    internal int OptionCount => _options.Length;
    internal Rect2 SegmentBounds => _buttons.Count == 0 ? default : _buttons[SelectedIndex].GetRect();

    internal bool Disabled
    {
        get => _disabled;
        set
        {
            _disabled = value;
            UpdateButtonAvailability();
        }
    }

    public override void _Ready()
    {
        if (UseStepper) BuildStepper();
    }

    internal void SetLocalizedOptions(int selectedIndex, params string[] keys) =>
        SetOptions(keys.Select(key => UiText.Label(key)), selectedIndex);

    internal void UseEtchedSelection()
    {
        _etchedSelection = true;
        foreach (var button in _buttons) UseEtchedSelection(button);
    }

    internal void SetOptions(IEnumerable<string> options, int selectedIndex)
    {
        var labels = options.ToArray();
        ArgumentOutOfRangeException.ThrowIfNegative(selectedIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(selectedIndex, labels.Length);
        if (!labels.SequenceEqual(_options))
        {
            _options = labels;
            if (!UseStepper) BuildSegments();
        }
        ShowSelection(selectedIndex);
        UpdateButtonAvailability();
    }

    private void BuildStepper()
    {
        _previous = AddStepButton("Previous", "‹", -1);
        _value = new Label
        {
            Name = "Value",
            ThemeTypeVariation = "SeaInkSettingValue",
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_value);
        _next = AddStepButton("Next", "›", 1);
        UpdateButtonAvailability();
    }

    private Button AddStepButton(string name, string glyph, int offset)
    {
        var button = NewButton(name, glyph);
        button.CustomMinimumSize = new Vector2(TargetHeight, TargetHeight);
        button.SizeFlagsHorizontal = SizeFlags.Fill;
        button.Pressed += () => ChangeSelection(Mathf.PosMod(SelectedIndex + offset, OptionCount));
        return button;
    }

    private void BuildSegments()
    {
        foreach (var button in _buttons)
        {
            RemoveChild(button);
            button.QueueFree();
        }
        _buttons.Clear();
        var group = new ButtonGroup();
        for (int index = 0; index < _options.Length; index++)
        {
            int option = index;
            var button = NewButton($"Choice{index}", _options[index]);
            button.AccessibilityName = ContextDescription(button.Text);
            button.ToggleMode = true;
            button.ButtonGroup = group;
            if (_etchedSelection) UseEtchedSelection(button);
            button.Pressed += () => ChangeSelection(option);
        }
    }

    private static void UseEtchedSelection(Button button)
    {
        button.AddThemeStyleboxOverride("pressed", button.GetThemeStylebox("normal"));
        button.AddThemeStyleboxOverride("hover_pressed", button.GetThemeStylebox("hover"));
    }

    private Button NewButton(string name, string text)
    {
        var button = new Button
        {
            Name = name,
            Text = text,
            TooltipText = TooltipText,
            CustomMinimumSize = new Vector2(0f, TargetHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = "SeaInkOption",
        };
        AddChild(button);
        _buttons.Add(button);
        return button;
    }

    private void ChangeSelection(int index)
    {
        if (_disabled || index == SelectedIndex) return;
        ShowSelection(index);
        ValueChanged?.Invoke();
    }

    private void ShowSelection(int index)
    {
        SelectedIndex = index;
        if (UseStepper)
        {
            _value.Text = _options[index];
            _value.AccessibilityName = ContextDescription(_value.Text);
            _previous.AccessibilityName = ContextDescription(UiText.Label("UI_SETTINGS_STEP_PREVIOUS"));
            _next.AccessibilityName = ContextDescription(UiText.Label("UI_SETTINGS_STEP_NEXT"));
        }
        else
        {
            for (int option = 0; option < _buttons.Count; option++)
                _buttons[option].SetPressedNoSignal(option == index);
        }
    }

    private void UpdateButtonAvailability()
    {
        foreach (var button in _buttons)
            button.Disabled = _disabled || (UseStepper && OptionCount < 2);
    }

    private string ContextDescription(string text) =>
        UiText.Format("UI_SETTINGS_CHOICE_CONTEXT", Tr(AccessibilityName), text);
}
