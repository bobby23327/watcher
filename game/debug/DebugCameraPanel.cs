using Godot;
using System;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed class DebugCameraPanel(
    IReadOnlyList<ObservationPoint> points, Func<DebugPatrolStatus> readStatus, DebugCameraPanel.Commands commands,
    DebugPanelActions actions)
{
    internal sealed record Commands(Action PlayerView, Action Flight, Action<ObservationPoint> Viewpoint, Func<bool> IsFlying);
    internal static readonly DebugPanelId Id = new("Camera");
    private Label _cameraPosition;
    private Button _flight;

    internal static DebugPanelDefinition Register(
        IReadOnlyList<ObservationPoint> points, Func<DebugPatrolStatus> readStatus, Commands commands, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Camera, "镜头", DebugPanelAccess.LiveWorld, SearchEntries(points),
            body => new DebugCameraPanel(points, readStatus, commands, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries(IReadOnlyList<ObservationPoint> points)
    {
        var entries = new List<DebugSearchEntry>
        {
            new("PlayerView", "玩家镜头", "返回 巡视 第一人称"),
            new("Flight", "自由飞行", "观察 WASD 升降 fly F6"),
            new("CameraPosition", "镜头位置", "坐标 position")
        };
        foreach (var point in points)
            entries.Add(new(ViewpointName(point), point.Title, $"机位 观测点 {point.Name}"));
        return entries.ToArray();
    }

    private DebugPanelView Build(VBoxContainer body)
    {
        var controls = AddSection(body);
        _cameraPosition = AddReading(controls, "CameraPosition");
        var row = AddRow(controls);
        var player = AddButton(row, "PlayerView", "返回玩家镜头", () => Request(commands.PlayerView));
        _flight = AddButton(row, "Flight", "自由飞行", () => Request(commands.Flight));
        player.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _flight.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        AddReading(controls, "", "在画面区右键环视，滚轮缩放");
        var bookmarks = AddSection(body, "机位");
        foreach (var point in points)
            AddButton(bookmarks, ViewpointName(point), point.Title, () => Request(() => commands.Viewpoint(point)));
        return new(body, Refresh);
    }

    private static string ViewpointName(ObservationPoint point) => $"Viewpoint{point.Name}";

    private void Request(Action action)
    {
        if (actions.CanApply()) action();
    }

    private void Refresh()
    {
        bool flying = commands.IsFlying();
        SetButtonText(_flight, flying ? "继续飞行" : "自由飞行 · F6");
        _flight.TooltipText = flying ? "收起面板后自动继续飞行。F6 返回玩家镜头。" : "从当前视角开始自由飞行";
        var status = readStatus();
        var position = status.Position;
        SetLabel(_cameraPosition, $"{status.PositionLabel}   X {position.X:0.0}   Y {position.Y:0.0}   Z {position.Z:0.0} m");
    }
}
