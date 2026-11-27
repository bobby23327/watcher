using Godot;
using System;
using System.Text;

internal readonly record struct DebugPatrolStatus(bool Loading, Vector3 Position, string PositionLabel,
    string PlayerState, string VoyageState, string SeaState = "");

public sealed partial class DebugDiagnosticsPanel : VBoxContainer
{
    private enum LogFilter { All, Warning, Error, Action }

    private const float LogViewportHeight = 220f;
    private const double MillisecondsPerSecond = 1000d;
    private RuntimeDebugLog _log;
    private Func<DebugPatrolStatus> _readStatus;
    private Label _performance, _position, _patrol, _sea, _logSummary;
    private OptionButton _level;
    private LineEdit _search;
    private Button _copy;
    private RichTextLabel _logText;
    private RuntimeDebugLog.Snapshot _snapshot;
    private long _revision = -1;

    internal void Bind(RuntimeDebugLog log, Func<DebugPatrolStatus> readStatus)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(readStatus);
        if (_log != null) throw new InvalidOperationException("Diagnostics is already bound.");
        _log = log;
        _readStatus = readStatus;
        _performance = AddReadout("Performance");
        _position = AddReadout("Position");
        _patrol = AddReadout("Patrol");
        _sea = AddReadout("SeaState");
        AddLogToolbar();
        AddLogOutput();
    }

    internal void Refresh()
    {
        if (!IsVisibleInTree()) return;
        RefreshReadouts();
        if (ReadLatestLog()) RenderLog();
    }

    internal bool TryDismissPopup()
    {
        var popup = _level.GetPopup();
        if (!popup.Visible) return false;
        popup.Hide();
        return true;
    }

    private Label AddReadout(string name)
    {
        var label = new Label { Name = name, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        AddChild(label);
        return label;
    }

    private void AddLogToolbar()
    {
        var toolbar = new HBoxContainer { Name = "LogFilters" };
        AddChild(toolbar);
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

        _copy = new Button { Name = "CopyLogs", Text = "复制", TooltipText = "复制当前筛选结果", Disabled = true };
        _copy.Pressed += CopyLog;
        toolbar.AddChild(_copy);
    }

    private void AddLogOutput()
    {
        _logSummary = AddReadout("LogSummary");
        _logText = new RichTextLabel
        {
            Name = "LogOutput", CustomMinimumSize = new(0, LogViewportHeight),
            SelectionEnabled = true, ContextMenuEnabled = true, ScrollFollowing = true
        };
        AddChild(_logText);
    }

    private void RefreshReadouts()
    {
        SetText(_performance, $"{Performance.GetMonitor(Performance.Monitor.TimeFps):0} FPS" +
            $"  ·  帧 {Milliseconds(Performance.Monitor.TimeProcess):0.00} ms" +
            $"  ·  物理 {Milliseconds(Performance.Monitor.TimePhysicsProcess):0.00} ms");
        var status = _readStatus();
        var position = status.Position;
        SetText(_position, $"{status.PositionLabel}  X {position.X:0.00}  Y {position.Y:0.00}  Z {position.Z:0.00} m");
        var patrol = string.IsNullOrEmpty(status.VoyageState)
            ? status.PlayerState : $"{status.PlayerState}  ·  {status.VoyageState}";
        SetText(_patrol, status.Loading ? $"{patrol}  ·  航程恢复中" : patrol);
        _sea.Visible = !string.IsNullOrEmpty(status.SeaState);
        SetText(_sea, status.SeaState);
    }

    private static double Milliseconds(Performance.Monitor monitor) =>
        Performance.GetMonitor(monitor) * MillisecondsPerSecond;

    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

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
        foreach (var entry in _snapshot.Entries)
        {
            if (!MatchesFilter(entry, level, needle)) continue;
            if (count++ > 0) text.AppendLine();
            AppendLogLine(text, entry);
        }
        string formatted = text.ToString();
        if (_logText.Text != formatted) _logText.Text = formatted;
        UpdateCopyState(count);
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

    private static void AppendLogLine(StringBuilder text, RuntimeDebugLog.Entry entry)
    {
        string level = entry.Level switch
        {
            RuntimeDebugLog.Severity.Warning => "警告",
            RuntimeDebugLog.Severity.Error => "错误",
            RuntimeDebugLog.Severity.Action => "操作",
            _ => throw new ArgumentOutOfRangeException(nameof(entry), entry.Level, "Unknown log severity.")
        };
        text.Append($"{entry.Timestamp:HH:mm:ss}  {level}  {entry.Message}");
        if (entry.Source.Length > 0) text.Append("  [").Append(entry.Source).Append(']');
    }

    private void UpdateCopyState(int matches)
    {
        _copy.Disabled = matches == 0 || !DisplayServer.HasFeature(DisplayServer.Feature.Clipboard);
        var summary = matches > 0 ? $"显示 {matches} 条记录" : "无匹配记录";
        SetText(_logSummary, _snapshot.Dropped == 0 ? summary : $"{summary}  ·  已覆盖 {_snapshot.Dropped} 条旧记录");
    }

    private void CopyLog()
    {
        if (_copy.Disabled) return;
        DisplayServer.ClipboardSet(_logText.Text);
        _logSummary.Text = "已复制筛选结果";
    }
}
