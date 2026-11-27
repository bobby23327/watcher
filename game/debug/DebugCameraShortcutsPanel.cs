using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static DebugConsoleControls;

internal sealed class DebugCameraShortcutsPanel(IReadOnlyList<ObservationPoint> points,
    DebugCameraShortcuts shortcuts, Func<DebugCameraPose> capture, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("CameraShortcuts");
    private const int Clear = 0;
    private const int Capture = 1;
    private const int FirstPreset = 3;
    private const string Table = "CameraShortcutTable";
    private readonly List<MenuButton> _cells = new();

    internal static DebugPanelDefinition Register(IReadOnlyList<ObservationPoint> points, Func<DebugCameraShortcuts> shortcuts,
        Func<DebugCameraPose> capture, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Camera, "机位快捷键", DebugPanelAccess.LiveWorld,
            [new(Table, "机位快捷键", "快捷槽 绑定 记录当前视角 Shift Ctrl F1 F12 bookmark hotkey")],
            body => new DebugCameraShortcutsPanel(points, shortcuts(), capture, actions).Build(body));

    private DebugPanelView Build(VBoxContainer body)
    {
        var section = AddSection(body);
        AddReading(section, "", "点击表格分配机位或记录当前视角。按组合键跳转。", wrap: true);
        var grid = new GridContainer { Name = Table, Columns = 1 + DebugCameraShortcut.Columns.Length };
        section.AddChild(grid);
        AddReading(grid, "", "键位");
        foreach (var modifier in DebugCameraShortcut.Columns)
            AddReading(grid, "", DebugCameraShortcut.ModifierLabel(modifier)).HorizontalAlignment = HorizontalAlignment.Center;
        for (Key key = Key.F1; key <= Key.F12; key++)
        {
            AddReading(grid, "", key.ToString()).VerticalAlignment = VerticalAlignment.Center;
            foreach (var modifier in DebugCameraShortcut.Columns) BuildCell(grid, new(key, modifier));
        }
        return new(body, static () => { }, DismissPopup);
    }

    private void BuildCell(GridContainer grid, DebugCameraShortcut shortcut)
    {
        var cell = new MenuButton
        {
            Name = "Shortcut" + shortcut.Id,
            Flat = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All
        };
        grid.AddChild(cell);
        _cells.Add(cell);
        var popup = cell.GetPopup();
        popup.AddItem("记录当前视角", Capture);
        popup.AddItem("清空槽位", Clear);
        popup.AddSeparator("预设机位");
        for (int i = 0; i < points.Count; i++) popup.AddItem(points[i].Title, FirstPreset + i);
        popup.IdPressed += id => Assign(cell, shortcut, id);
        UpdateCell(cell, shortcut);
    }

    private void Assign(MenuButton cell, DebugCameraShortcut shortcut, long item)
    {
        if (!actions.CanApply()) return;
        DebugCameraShortcuts.Target target = item switch
        {
            Clear => null,
            Capture => new DebugCameraShortcuts.Saved(capture()),
            _ => new DebugCameraShortcuts.Preset(points[checked((int)item - FirstPreset)].Name.ToString())
        };
        shortcuts.Assign(shortcut, target);
        UpdateCell(cell, shortcut);
        actions.Report(item == Clear ? $"已清空 {shortcut.Label}" : $"已将 {shortcut.Label} 分配为 {cell.Text}");
    }

    private void UpdateCell(MenuButton cell, DebugCameraShortcut shortcut)
    {
        cell.Text = shortcuts.Get(shortcut) switch
        {
            null => "未分配",
            DebugCameraShortcuts.Saved => "自定义视角",
            DebugCameraShortcuts.Preset preset =>
                points.FirstOrDefault(point => point.Name.ToString() == preset.Id)?.Title ?? $"机位已移除（{preset.Id}）",
            _ => throw new InvalidOperationException($"Unknown camera shortcut target for {shortcut.Label}.")
        };
        cell.TooltipText = $"{shortcut.Label} · {cell.Text}";
    }

    private bool DismissPopup() => _cells.Any(cell => Dismiss(cell.GetPopup()));
}
