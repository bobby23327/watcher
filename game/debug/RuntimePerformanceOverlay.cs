using Godot;
using System;
using static Godot.Performance.Monitor;

public sealed partial class RuntimePerformanceOverlay : CanvasLayer
{
    private const int OverlayLayer = 21;
    private const int ScreenInset = 12;
    private const int PanelWidth = 360;
    private const ulong RefreshIntervalUsec = 250_000;
    private const double BytesPerMib = 1024d * 1024d;
    private const double MillisecondsPerSecond = 1000d;
    private const float FullCircleDegrees = 360f;
    private const float HalfCircleDegrees = 180f;
    private const float OctantDegrees = 45f;
    private const float HalfOctantDegrees = 22.5f;
    private const float MetersPerKilometer = 1000f;
    private const double ClockRateTolerance = 0.05d;
    private static readonly string[] CompassOctants = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];
    private static readonly float[] BeaufortUpperBoundsMps =
        [0.3f, 1.6f, 3.4f, 5.5f, 8.0f, 10.8f, 13.9f, 17.2f, 20.8f, 24.5f, 28.5f, 32.7f];
    private readonly DebugFrameIntervals _intervals = new();
    private WatchStation _station;
    private PanelContainer _panel;
    private Label _readout;
    private Label _weatherReadout;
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
        var content = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _readout = new Label { Name = "Readout", MouseFilter = Control.MouseFilterEnum.Ignore };
        var divider = new HSeparator { MouseFilter = Control.MouseFilterEnum.Ignore };
        _weatherReadout = new Label { Name = "WeatherReadout", MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddChild(_readout);
        content.AddChild(divider);
        content.AddChild(_weatherReadout);
        _panel.AddChild(content);
        AddChild(_panel);
        Hide();
        SetProcess(false);
    }

    internal void Bind(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        if (_station != null || !IsInsideTree() || !station.IsNodeReady()
            || station.Ocean == null || station.Exposure == null || station.Clock == null)
            throw new InvalidOperationException("Bind the performance overlay once the watch station is ready.");
        _station = station;
    }

    internal void Toggle()
    {
        if (_station == null)
            throw new InvalidOperationException("The performance overlay must be bound before use.");
        Visible = !Visible;
        SetProcess(Visible);
        _intervals.Reset();
        if (Visible) Refresh(Time.GetTicksUsec());
    }

    internal void SetCaptureSuppressed(bool suppressed) => _panel.Visible = !suppressed;

    public override void _ExitTree()
    {
        _station = null;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksUsec();
        _intervals.Append(now);
        if (now >= _nextRefresh) Refresh(now);
    }

    private void Refresh(ulong now)
    {
        _nextRefresh = now + RefreshIntervalUsec;
        DebugConsoleControls.SetLabel(_readout, FormatPerformanceReadout());
        if (IsInstanceValid(_station) && IsInstanceValid(_station.Ocean))
            DebugConsoleControls.SetLabel(_weatherReadout, FormatWeatherReadout());
    }

    private string FormatPerformanceReadout()
    {
        var p95 = _intervals.Count > 0 ? $"{_intervals.Percentiles().P95:0.0} ms" : "…";
        return $"{Performance.GetMonitor(TimeFps):0} FPS   ·   帧间隔 P95 {p95}\n" +
               $"处理 {Milliseconds(TimeProcess):0.00} ms   ·   物理 {Milliseconds(TimePhysicsProcess):0.00} ms\n" +
               $"内存 {System.Environment.WorkingSet / BytesPerMib:N0} MiB   ·   " +
               $"显存 {Performance.GetMonitor(RenderVideoMemUsed) / BytesPerMib:N0} MiB\n" +
               $"节点 {Performance.GetMonitor(ObjectNodeCount):N0}   ·   资源 {Performance.GetMonitor(ObjectResourceCount):N0}\n" +
               $"渲染图元 {Performance.GetMonitor(RenderTotalPrimitivesInFrame):N0}\n" +
               $"绘制调用 {Performance.GetMonitor(RenderTotalDrawCallsInFrame):N0}";
    }

    private string FormatWeatherReadout()
    {
        var weather = _station.Ocean;
        var position = GetViewport()?.GetCamera3D()?.GlobalPosition ?? weather.GlobalPosition;
        var air = weather.SampleAt(position);
        float from = WrapDisplayDegrees(air.WindFromDegrees);
        float toward = WrapDisplayDegrees(from + HalfCircleDegrees);
        float gust = weather.GustAt(air.Wind, position);
        string shelter = _station.Exposure.Sample(position).Sheltered ? "室内遮蔽" : "室外";
        string summary =
            $"雨量 {air.RainRate:0.0} mm/h   ·   风速 {air.WindSpeed:0.0} m/s ({BeaufortForce(air.WindSpeed)}级)\n" +
            $"来风 {from:0.0}° {CompassLabel(from)}   ·   吹向 {toward:0.0}° {CompassLabel(toward)}\n" +
            $"阵风 {gust:0.00}   ·   {shelter}   ·   {FormatClockStatus(_station.Clock)}\n" +
            $"天气 {FormatWeatherProgram(weather)}";
        return weather.CloudWallActive ? $"{summary}\n{FormatCloudWall(weather, position)}" : summary;
    }

    private static string FormatClockStatus(IslandClock clock)
    {
        string time = DebugConsoleControls.FormatClock(clock.MinuteOfDay);
        double rate = clock.RateMultiplier;
        if (Math.Abs(rate - IslandClock.StandardRate) < ClockRateTolerance) return $"岛时 {time}";
        return rate <= 0d ? $"岛时 {time} (暂停)" : $"岛时 {time} ({rate:0.#}×)";
    }

    private static string FormatWeatherProgram(Weather weather)
    {
        string title = weather.CurrentProgramLabel;
        return weather.HasAirOverrides ? $"{title} · 手动" : title;
    }

    private static string FormatCloudWall(Weather weather, Vector3 position)
    {
        float distance = weather.CloudWallDistanceAt(position);
        string forming = weather.CloudWallStrength < 1f ? "形成中 · " : "";
        float from = WrapDisplayDegrees(weather.CloudWallFromDegrees);
        return distance > 0f
            ? $"云墙 {forming}来向 {from:0.0}° · 距 {distance / MetersPerKilometer:0.0} km"
            : $"云墙 {forming}锋面已过";
    }

    private static int BeaufortForce(float windSpeedMps)
    {
        for (int force = 0; force < BeaufortUpperBoundsMps.Length; force++)
            if (windSpeedMps < BeaufortUpperBoundsMps[force]) return force;
        return BeaufortUpperBoundsMps.Length;
    }

    private static float WrapDisplayDegrees(float degrees)
    {
        float normalized = Mathf.PosMod(degrees, FullCircleDegrees);
        float rounded = MathF.Round(normalized * 10f) / 10f;
        return rounded >= FullCircleDegrees ? 0f : rounded;
    }

    private static string CompassLabel(float degrees)
    {
        int octant = (int)MathF.Floor((Mathf.PosMod(degrees, FullCircleDegrees) + HalfOctantDegrees) / OctantDegrees)
            % CompassOctants.Length;
        return CompassOctants[octant];
    }

    private static double Milliseconds(Performance.Monitor monitor) =>
        Performance.GetMonitor(monitor) * MillisecondsPerSecond;
}
