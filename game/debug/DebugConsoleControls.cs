using Godot;
using System;

internal static class DebugConsoleControls
{
    private const int FieldWidth = 100;

    internal static VBoxContainer AddColumn(Control parent)
    {
        var column = new VBoxContainer();
        parent.AddChild(column);
        return column;
    }

    internal static HBoxContainer AddRow(Control parent)
    {
        var row = new HBoxContainer();
        parent.AddChild(row);
        return row;
    }

    internal static VBoxContainer AddSection(Control parent, string title = "")
    {
        var section = new PanelContainer { ThemeTypeVariation = "DebugSection" };
        parent.AddChild(section);
        var column = AddColumn(section);
        if (title.Length > 0) AddReading(column, "", title, "DebugHeading");
        return column;
    }

    internal static Button AddButton(Control parent, string name, string text, Action action)
    {
        var button = new Button { Text = text };
        if (name.Length > 0) button.Name = name;
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    internal static Label AddReading(Control parent, string name, string text = "", string variant = "DebugSecondary",
        bool wrap = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            ThemeTypeVariation = variant,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        if (name.Length > 0) label.Name = name;
        parent.AddChild(label);
        return label;
    }

    internal static void SetLabel(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    internal static void SetButtonText(Button button, string text)
    {
        if (button.Text != text) button.Text = text;
    }

    internal static SpinBox Number(string name, string suffix, double maximum, double step) => new()
    {
        Name = name, MaxValue = maximum, Step = step, Suffix = suffix,
        CustomMinimumSize = new Vector2(FieldWidth, 0),
        Alignment = HorizontalAlignment.Right
    };

    internal static SpinBox AddNumber(VBoxContainer parent, string name, string title, string suffix,
        double maximum, double step)
    {
        var row = AddRow(parent);
        AddReading(row, "", title, "Label").SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var field = Number(name, suffix, maximum, step);
        row.AddChild(field);
        return field;
    }

    internal static HSlider AddSlider(VBoxContainer parent, string name)
    {
        var slider = new HSlider { Name = name, Scrollable = false };
        parent.AddChild(slider);
        return slider;
    }

    internal static void BindQuantity(SpinBox number, HSlider slider, DebugPanelActions actions,
        Action<double> apply, Func<double, string> describe)
    {
        number.Share(slider);
        bool dragging = false;
        slider.DragStarted += () => dragging = true;
        slider.DragEnded += changed =>
        {
            dragging = false;
            if (changed && actions.CanApply()) actions.Report(describe(number.Value));
        };
        number.ValueChanged += value =>
        {
            if (!actions.CanApply()) return;
            if (!double.IsFinite(value) || value < number.MinValue || value > number.MaxValue)
            {
                actions.Report($"请输入 {number.MinValue:0.##}–{number.MaxValue:0.##} 范围内的数值", failed: true);
                return;
            }
            apply(value);
            if (!dragging) actions.Report(describe(value));
        };
    }

    internal static void SetNumber(SpinBox number, double value)
    {
        if (!number.GetLineEdit().IsEditing() && !Mathf.IsEqualApprox(number.Value, value))
            number.SetValueNoSignal(value);
    }

    internal static bool Dismiss(PopupMenu popup)
    {
        if (!popup.Visible) return false;
        popup.Hide();
        return true;
    }

    internal static string FormatClock(int minutes) =>
        $"{minutes / IslandClock.MinutesPerHour:00}:{minutes % IslandClock.MinutesPerHour:00}";
}
