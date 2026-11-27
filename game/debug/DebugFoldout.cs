using Godot;
using static DebugConsoleControls;

internal partial class DebugFoldout : VBoxContainer
{
    private Button _toggle;
    internal VBoxContainer Content { get; private set; }

    internal static DebugFoldout AddTo(Control parent, string title)
    {
        var group = new DebugFoldout();
        parent.AddChild(group);
        group.Build(title);
        return group;
    }

    private void Build(string title)
    {
        _toggle = new Button { ToggleMode = true, Alignment = HorizontalAlignment.Left };
        AddChild(_toggle);
        Content = AddColumn(this);
        _toggle.Toggled += open => UpdateExpanded(title, open);
        UpdateExpanded(title, false);
    }

    private void UpdateExpanded(string title, bool open)
    {
        _toggle.Text = $"{(open ? "▾" : "▸")}  {title}";
        Content.Visible = open;
    }

    internal void Expand() => _toggle.ButtonPressed = true;
}
