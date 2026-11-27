using Godot;
using System;
using static DebugConsoleControls;

internal sealed class DebugRenderPanel(IslandVisit visit, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Render");
    internal const string PaintParametersTarget = "OilPaintPanel";
    private const string PaintPanelPath = "res://game/debug/render/oil_paint_panel.tscn";
    private OilPaintPanel _oilPaint;
    private CheckButton _valueStudy, _paint;

    internal static DebugPanelDefinition Register(IslandVisit visit, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Render, "渲染", DebugPanelAccess.LiveWorld,
        [
            new("ValueStudy", "灰阶", "亮度 黑白 光照 F2"),
            new("RenderPaint", "油画滤镜开关", "笔触 F4"),
            new(PaintParametersTarget, "油画参数", "预设 算法 分屏对照 保存 读回 恢复默认 F3")
        ], body => new DebugRenderPanel(visit, actions).Build(body));

    private DebugPanelView Build(VBoxContainer body)
    {
        var display = AddSection(body, "画面");
        _valueStudy = AddToggle(display, "ValueStudy", "灰阶  [F2]", ToggleValueStudy);
        _paint = AddToggle(display, "RenderPaint", "油画滤镜  [F4]", TogglePaint);
        var parameters = DebugFoldout.AddTo(body, "油画参数  [F3]");
        var scene = GD.Load<PackedScene>(PaintPanelPath)
            ?? throw new InvalidOperationException($"Missing debug render panel {PaintPanelPath}.");
        _oilPaint = scene.Instantiate<OilPaintPanel>();
        parameters.Content.AddChild(_oilPaint);
        _oilPaint.UseEmbeddedLayout();
        _oilPaint.Bind(visit);
        _oilPaint.SetOpen(true);
        _oilPaint.OperationCompleted += actions.Report;
        return new(body, Refresh, _oilPaint.TryDismissPopup, _oilPaint.SetEditingEnabled);
    }

    private static CheckButton AddToggle(Control parent, string name, string text, BaseButton.ToggledEventHandler change)
    {
        var toggle = new CheckButton { Name = name, Text = text };
        parent.AddChild(toggle);
        toggle.Toggled += change;
        return toggle;
    }

    private void ToggleValueStudy(bool enabled)
    {
        actions.Apply(enabled ? "已启用灰阶" : "已恢复彩色", () => visit.SetValueStudy(enabled));
        _valueStudy.SetPressedNoSignal(visit.ValueStudy);
    }

    private void TogglePaint(bool enabled)
    {
        actions.Apply(enabled ? "已启用油画滤镜" : "已关闭油画滤镜", () => visit.Paint.SetPaintEnabled(enabled));
        Refresh();
    }

    private void Refresh()
    {
        _valueStudy.SetPressedNoSignal(visit.ValueStudy);
        _paint.SetPressedNoSignal(visit.Paint.PaintEnabled);
        if (_oilPaint.IsVisibleInTree()) _oilPaint.RefreshFromVisit();
    }
}
