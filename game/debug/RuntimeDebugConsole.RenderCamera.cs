using Godot;
using System;
using System.Collections.Generic;

public partial class RuntimeDebugConsole
{
    private const string PaintPanelPath = "res://game/debug/render/oil_paint_panel.tscn";
    private OilPaintPanel _oilPaint;
    private DebugDiagnosticsPanel _diagnostics;
    private CheckButton _valueStudy;
    private Label _cameraPosition;

    private void BuildRender(VBoxContainer page)
    {
        _valueStudy = new CheckButton { Name = "ValueStudy", Text = "灰阶  [F2]" };
        _valueStudy.Toggled += ToggleValueStudy;
        page.AddChild(_valueStudy);
        Index(Page.Render, _valueStudy, "灰阶", "亮度 黑白 光照 F2");
        var scene = GD.Load<PackedScene>(PaintPanelPath)
            ?? throw new InvalidOperationException($"Missing debug render panel {PaintPanelPath}.");
        _oilPaint = scene.Instantiate<OilPaintPanel>();
        page.AddChild(_oilPaint);
        _oilPaint.UseEmbeddedLayout();
        _oilPaint.Bind(_visit);
        _oilPaint.SetOpen(true);
        _oilPaint.OperationCompleted += RecordPaintAction;
        Index(Page.Render, _oilPaint, "油画滤镜", "启用 F4 预设 算法 分屏对照 参数 保存 读回 恢复默认");
    }

    private void ToggleValueStudy(bool enabled)
    {
        ApplyAction(enabled ? "已启用灰阶" : "已恢复彩色", () => _visit.SetValueStudy(enabled));
        _valueStudy.SetPressedNoSignal(_visit.ValueStudy);
    }

    private void RecordPaintAction(string message, bool failed) => ShowAction(message, failed);

    private void RefreshRender()
    {
        _valueStudy.SetPressedNoSignal(_visit.ValueStudy);
        _oilPaint.RefreshFromVisit();
    }

    private void BuildCamera(VBoxContainer page, IReadOnlyList<ObservationPoint> points)
    {
        _cameraPosition = AddReading(page, "CameraPosition");
        var row = AddRow(page);
        var player = AddButton(row, "PlayerView", "玩家镜头", () => RequestCamera(PlayerViewRequested));
        var flight = AddButton(row, "Flight", "自由飞行", () => RequestCamera(FlightRequested));
        player.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        flight.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Index(Page.Camera, player, player.Text, "返回 巡视 第一人称");
        Index(Page.Camera, flight, flight.Text, "观察 WASD 升降");
        AddReading(page, "").Text = "在画面区右键环视，滚轮缩放";
        page.AddChild(new HSeparator());
        foreach (var point in points)
        {
            var button = AddButton(page, $"Viewpoint{point.Name}", point.Title,
                () => RequestCamera(() => ViewpointRequested?.Invoke(point)));
            Index(Page.Camera, button, point.Title, $"机位 观测点 {point.Name}");
        }
    }

    private void RequestCamera(Action request)
    {
        if (CanApply()) request?.Invoke();
    }

    private void RefreshCamera()
    {
        var status = _readStatus();
        var position = status.Position;
        SetLabel(_cameraPosition, $"{status.PositionLabel}   X {position.X:0.0}   Y {position.Y:0.0}   Z {position.Z:0.0} m");
    }

    private void BuildDiagnostics(VBoxContainer page)
    {
        _diagnostics = new DebugDiagnosticsPanel { Name = "RuntimeDiagnostics" };
        page.AddChild(_diagnostics);
        _diagnostics.Bind(_log, _readStatus);
        Index(Page.Diagnostics, _diagnostics, "运行时读数和日志", "帧率 FPS 帧耗时 位置 航程 海况 警告 错误 筛选 复制");
    }
}
