using Godot;
using System;
using static Godot.Performance.Monitor;

public sealed partial class RuntimePerformanceOverlay : CanvasLayer
{
    private const int OverlayLayer = 21;
    private const int ScreenInset = 12;
    private const int PanelWidth = 310;
    private const ulong RefreshIntervalUsec = 250_000;
    private const double BytesPerMib = 1024d * 1024d;
    private const double MillisecondsPerSecond = 1000d;
    private readonly DebugFrameIntervals _intervals = new();
    private PanelContainer _panel;
    private Label _readout;
    private ulong _nextRefresh;

    public override void _Ready()
    {
        Layer = OverlayLayer;
        ProcessMode = ProcessModeEnum.Always;
        var theme = GD.Load<Theme>(RuntimeDebugConsole.ThemePath)
            ?? throw new InvalidOperationException($"Missing debug theme at {RuntimeDebugConsole.ThemePath}.");
        _panel = new PanelContainer
        {
            Theme = theme, Position = new(ScreenInset, ScreenInset), CustomMinimumSize = new(PanelWidth, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _readout = new Label { Name = "Readout", MouseFilter = Control.MouseFilterEnum.Ignore };
        _panel.AddChild(_readout);
        AddChild(_panel);
        Hide();
        SetProcess(false);
    }

    internal void Toggle()
    {
        Visible = !Visible;
        SetProcess(Visible);
        _intervals.Reset();
        if (Visible) Refresh(Time.GetTicksUsec());
    }

    internal void SetCaptureSuppressed(bool suppressed) => _panel.Visible = !suppressed;

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksUsec();
        _intervals.Append(now);
        if (now >= _nextRefresh) Refresh(now);
    }

    private void Refresh(ulong now)
    {
        _nextRefresh = now + RefreshIntervalUsec;
        var p95 = _intervals.Count > 0 ? $"{_intervals.Percentiles().P95:0.0} ms" : "…";
        DebugConsoleControls.SetLabel(_readout,
            $"{Performance.GetMonitor(TimeFps):0} FPS   ·   帧间隔 P95 {p95}\n" +
            $"处理 {Milliseconds(TimeProcess):0.00} ms   ·   物理 {Milliseconds(TimePhysicsProcess):0.00} ms\n" +
            $"内存 {System.Environment.WorkingSet / BytesPerMib:N0} MiB   ·   " +
            $"显存 {Performance.GetMonitor(RenderVideoMemUsed) / BytesPerMib:N0} MiB\n" +
            $"节点 {Performance.GetMonitor(ObjectNodeCount):N0}   ·   资源 {Performance.GetMonitor(ObjectResourceCount):N0}\n" +
            $"渲染图元 {Performance.GetMonitor(RenderTotalPrimitivesInFrame):N0}\n" +
            $"绘制调用 {Performance.GetMonitor(RenderTotalDrawCallsInFrame):N0}");
    }

    private static double Milliseconds(Performance.Monitor monitor) =>
        Performance.GetMonitor(monitor) * MillisecondsPerSecond;
}
