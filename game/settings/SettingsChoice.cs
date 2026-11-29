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
    private bool _disabled;

    internal event Action ValueChanged;
    internal int SelectedIndex { get; private set; }
    internal int OptionCount => _options.Length;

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
        AddStepButton("Previous", "‹", "UI_SETTINGS_STEP_PREVIOUS", -1);
        _value = new Label
        {
            Name = "Value",
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_value);
        AddStepButton("Next", "›", "UI_SETTINGS_STEP_NEXT", 1);
        UpdateButtonAvailability();
    }

    private void AddStepButton(string name, string glyph, string actionKey, int offset)
    {
        var button = NewButton(name, glyph);
        button.CustomMinimumSize = new Vector2(TargetHeight, TargetHeight);
        button.SizeFlagsHorizontal = SizeFlags.Fill;
        button.AccessibilityName = ContextDescription(UiText.Label(actionKey));
        button.Pressed += () => ChangeSelection(Mathf.PosMod(SelectedIndex + offset, OptionCount));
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
            button.Pressed += () => ChangeSelection(option);
        }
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
        UiText.Format("UI_SETTINGS_CHOICE_CONTEXT", AccessibilityName, text);
}
