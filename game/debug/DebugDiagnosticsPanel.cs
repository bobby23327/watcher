using Godot;
using System;
using System.Text;
using static DebugConsoleControls;

internal readonly record struct DebugPatrolStatus(Vector3 Position, string PositionLabel,
    string PlayerState, string VoyageState, string SeaState);

public sealed partial class DebugDiagnosticsPanel : VBoxContainer
{
    private enum LogFilter { All, Warning, Error, Action }
    internal static readonly DebugPanelId Id = new("Diagnostics");
    private const float LogViewportHeight = 220f;
    private const double MillisecondsPerSecond = 1000d;
    private readonly DebugFrameIntervals _intervals = new();
    private RuntimeDebugLog _log;
    private Func<DebugPatrolStatus> _readStatus;
    private Label _performance, _frameTail, _position, _patrol, _sea, _logSummary;
    private OptionButton _level;
    private LineEdit _search;
    private Button _copy;
    private RichTextLabel _logText;
    private RuntimeDebugLog.Snapshot _snapshot;
    private long _revision = -1;

    internal int FrameSampleCount => _intervals.Count;

    internal static DebugPanelDefinition Register(RuntimeDebugLog log, Func<DebugPatrolStatus> readStatus) =>
        new(Id, DebugPanelGroup.Diagnostics, "诊断", DebugPanelAccess.DuringRestore,
        [
            new("FrameTail", "整帧耗时", "帧间隔 P50 P95 P99 性能"),
            new("Performance", "帧率与回调", "FPS CPU 物理 开销"),
            new("Position", "海图或场景坐标", "站点 位置"),
            new("LogSearch", "筛选日志", "警告 错误 操作 log"),
            new("CopyLogs", "复制日志", "诊断 错误")
        ], body => Build(body, log, readStatus));

    private static DebugPanelView Build(VBoxContainer body, RuntimeDebugLog log, Func<DebugPatrolStatus> readStatus)
    {
        var panel = new DebugDiagnosticsPanel { Name = "RuntimeDiagnostics" };
        body.AddChild(panel);
        panel.Bind(log, readStatus);
        return new(body, panel.Refresh, panel.TryDismissPopup, panel.SetSampling);
    }

    public override void _Ready() => SetProcess(false);

    public override void _Process(double delta) => _intervals.Append(Time.GetTicksUsec());

    private void SetSampling(bool active)
    {
        _intervals.Reset();
        SetProcess(active);
    }

    private void Bind(RuntimeDebugLog log, Func<DebugPatrolStatus> readStatus)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(readStatus);
        if (_log != null) throw new InvalidOperationException("Diagnostics is already bound.");
        _log = log;
        _readStatus = readStatus;
        var performance = AddSection(this, "帧耗时");
        _frameTail = AddReading(performance, "FrameTail", variant: "Label", wrap: true);
        _performance = AddReading(performance, "Performance", wrap: true);
        var state = AddSection(this, "巡视状态");
        _position = AddReading(state, "Position", variant: "Label", wrap: true);
        _patrol = AddReading(state, "Patrol", wrap: true);
        _sea = AddReading(state, "SeaState", wrap: true);
        var logs = AddSection(this, "近期日志");
        AddLogToolbar(logs);
        AddLogOutput(logs);
    }

    private void Refresh()
    {
        RefreshReadouts();
        if (ReadLatestLog()) RenderLog();
    }

    private bool TryDismissPopup() => Dismiss(_level.GetPopup());

    private void AddLogToolbar(VBoxContainer section)
    {
        var toolbar = AddRow(section);
        toolbar.Name = "LogFilters";
        _level = new OptionButton { Name = "LogSeverity" };
        _level.AddItem("全部级别", (int)LogFilter.All);
        _level.AddItem("警告", (int)LogFilter.Warning);
        _level.AddItem("错误", (int)LogFilter.Error);
        _level.AddItem("操作", (int)LogFilter.Action);
        _level.Select(0);
        _level.ItemSelected += _ => ChangeFilter();
        toolbar.AddChild(_level);

        _search = new LineEdit
        {
            Name = "LogSearch", PlaceholderText = "筛选日志", ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _search.TextChanged += _ => ChangeFilter();
        toolbar.AddChild(_search);
        _copy = AddButton(toolbar, "CopyLogs", "复制", CopyLog);
        _copy.TooltipText = "复制当前筛选结果";
        _copy.Disabled = true;
    }

    private void AddLogOutput(VBoxContainer section)
    {
        _logSummary = AddReading(section, "LogSummary", wrap: true);
        _logText = new RichTextLabel
        {
            Name = "LogOutput", CustomMinimumSize = new(0, LogViewportHeight),
            SelectionEnabled = true, ContextMenuEnabled = true, ScrollFollowing = true
        };
        section.AddChild(_logText);
    }

    private void RefreshReadouts()
    {
        SetLabel(_frameTail, FrameTailText());
        SetLabel(_performance, $"{Performance.GetMonitor(Performance.Monitor.TimeFps):0} FPS" +
            $"  ·  处理 {Milliseconds(Performance.Monitor.TimeProcess):0.00} ms" +
            $"  ·  物理 {Milliseconds(Performance.Monitor.TimePhysicsProcess):0.00} ms");
        var status = _readStatus();
        var position = status.Position;
        SetLabel(_position, $"{status.PositionLabel}  X {position.X:0.00}  Y {position.Y:0.00}  Z {position.Z:0.00} m");
        SetLabel(_patrol, $"{status.PlayerState}  ·  {status.VoyageState}");
        SetLabel(_sea, status.SeaState);
    }

    private string FrameTailText()
    {
        if (_intervals.Count == 0) return "正在采集整帧间隔";
        var (median, p95, p99) = _intervals.Percentiles();
        return $"P50 {median:0.00}  ·  P95 {p95:0.00}  ·  P99 {p99:0.00} ms\n最近 {_intervals.Count} 帧";
    }

    private static double Milliseconds(Performance.Monitor monitor) =>
        Performance.GetMonitor(monitor) * MillisecondsPerSecond;

    private void ChangeFilter()
    {
        ReadLatestLog();
        RenderLog();
    }

    private bool ReadLatestLog()
    {
        if (!_log.TryReadSnapshot(_revision, out var snapshot)) return false;
        _snapshot = snapshot;
        _revision = snapshot.Revision;
        return true;
    }

    private void RenderLog()
    {
        var needle = _search.Text.Trim();
        var level = (LogFilter)_level.GetSelectedId();
        var text = new StringBuilder();
        int count = 0;
        var entries = _snapshot.Entries;
        for (int index = 0; index < entries.Length;)
        {
            int end = EndOfRun(entries, index);
            var latest = entries[end - 1];
            if (MatchesFilter(latest, level, needle))
            {
                if (count > 0) text.AppendLine();
                AppendLogLine(text, latest, end - index);
                count += end - index;
            }
            index = end;
        }
        string formatted = text.ToString();
        if (_logText.Text != formatted) _logText.Text = formatted;
        UpdateCopyState(count);
    }

    private static int EndOfRun(RuntimeDebugLog.Entry[] entries, int start)
    {
        var first = entries[start];
        int end = start + 1;
        while (end < entries.Length && entries[end].Level == first.Level &&
            entries[end].Message == first.Message && entries[end].Source == first.Source) end++;
        return end;
    }

    private static bool MatchesFilter(RuntimeDebugLog.Entry entry, LogFilter level, string needle)
    {
        bool levelMatch = level switch
        {
            LogFilter.All => true,
            LogFilter.Warning => entry.Level == RuntimeDebugLog.Severity.Warning,
            LogFilter.Error => entry.Level == RuntimeDebugLog.Severity.Error,
            LogFilter.Action => entry.Level == RuntimeDebugLog.Severity.Action,
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown diagnostics filter.")
        };
        return levelMatch && (needle.Length == 0 || entry.Message.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || entry.Source.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    private static void AppendLogLine(StringBuilder text, RuntimeDebugLog.Entry entry, int count)
    {
        string level = entry.Level switch
        {
            RuntimeDebugLog.Severity.Warning => "警告",
            RuntimeDebugLog.Severity.Error => "错误",
            RuntimeDebugLog.Severity.Action => "操作",
            _ => throw new ArgumentOutOfRangeException(nameof(entry), entry.Level, "Unknown log severity.")
        };
        text.Append($"{entry.Timestamp:HH:mm:ss}  {level}");
        if (count > 1) text.Append($" ×{count}");
        text.Append("  ").Append(entry.Message);
        if (entry.Source.Length > 0) text.Append("  [").Append(entry.Source).Append(']');
    }

    private void UpdateCopyState(int matches)
    {
        _copy.Disabled = matches == 0 || !DisplayServer.HasFeature(DisplayServer.Feature.Clipboard);
        var summary = matches > 0 ? $"显示 {matches} 条记录" : "无匹配记录";
        SetLabel(_logSummary, _snapshot.Dropped == 0 ? summary : $"{summary}  ·  已覆盖 {_snapshot.Dropped} 条旧记录");
    }

    private void CopyLog()
    {
        if (_copy.Disabled) return;
        DisplayServer.ClipboardSet(_logText.Text);
        SetLabel(_logSummary, "已复制筛选结果");
    }
}
