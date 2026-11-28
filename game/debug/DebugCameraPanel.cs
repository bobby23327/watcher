using Godot;
using System;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed class DebugCameraPanel(
    IReadOnlyList<ObservationPoint> points, DebugLocationRegistry locations,
    Func<DebugPatrolStatus> readStatus, DebugCameraPanel.Commands commands, DebugPanelActions actions)
{
    internal sealed record Commands(Action PlayerView, Action Flight, Action<ObservationPoint> Viewpoint,
        Action<string> Teleport, Func<bool> IsFlying, Func<bool> UpdateLocations);
    internal static readonly DebugPanelId Id = new("Camera");
    private Label _cameraPosition;
    private Button _flight;
    private HFlowContainer _locationTags;
    private Label _locationStatus;
    private int _locationRevision = -1;

    internal static DebugPanelDefinition Register(
        IReadOnlyList<ObservationPoint> points, DebugLocationRegistry locations,
        Func<DebugPatrolStatus> readStatus, Commands commands, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Camera, "镜头", DebugPanelAccess.LiveWorld, SearchEntries(points),
            body => new DebugCameraPanel(points, locations, readStatus, commands, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries(IReadOnlyList<ObservationPoint> points)
    {
        var entries = new List<DebugSearchEntry>
        {
            new("PlayerView", "玩家镜头", "返回 巡视 第一人称"),
            new("Flight", "自由飞行", "观察 WASD 升降 fly F6"),
            new("CameraPosition", "镜头位置", "坐标 position"),
            new("LocationTeleport", "地点传送", "岛屿 登陆点 快速传送 teleport")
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
        var places = AddSection(body, "地点传送");
        places.Name = "LocationTeleport";
        _locationTags = new HFlowContainer { Name = "LocationTags" };
        places.AddChild(_locationTags);
        _locationStatus = AddReading(places, "", "正在读取场景地点…");
        var bookmarks = AddSection(body, "机位");
        foreach (var point in points)
            AddButton(bookmarks, ViewpointName(point), point.Title, () => Request(() => commands.Viewpoint(point)));
        return new(body, Refresh);
    }

    private void RefreshLocationTags()
    {
        if (_locationRevision == locations.Revision) return;
        _locationRevision = locations.Revision;
        foreach (var child in _locationTags.GetChildren())
        {
            _locationTags.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var location in locations.Locations)
            AddButton(_locationTags, "", location.Title, () => Request(() => commands.Teleport(location.Id)));
    }

    private static string ViewpointName(ObservationPoint point) => $"Viewpoint{point.Name}";

    private void Request(Action action)
    {
        if (actions.CanApply()) action();
    }

    private void Refresh()
    {
        bool locationsReady = commands.UpdateLocations();
        RefreshLocationTags();
        _locationStatus.Visible = !locationsReady || locations.Count == 0;
        SetLabel(_locationStatus, locationsReady ? "当前没有可传送的地点" : "正在读取场景地点…");
        bool flying = commands.IsFlying();
        SetButtonText(_flight, flying ? "继续飞行" : "自由飞行 · F6");
        _flight.TooltipText = flying ? "收起面板继续飞行。F6 在当前位置恢复巡视。" : "从当前视角开始移动玩家";
        var status = readStatus();
        var position = status.Position;
        SetLabel(_cameraPosition, $"{status.PositionLabel}   X {position.X:0.0}   Y {position.Y:0.0}   Z {position.Z:0.0} m");
    }
}
