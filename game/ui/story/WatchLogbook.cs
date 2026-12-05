using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct UiLogEntry(string Id, string Title, string Source, string Time, string Body, Texture2D Art);

internal partial class WatchLogbook : Control
{
    private readonly List<(string Id, Button Button)> _entryRows = [];
    private string _lastFocusedId;

    internal event Action BackRequested;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildPage();
        Resized += FitPage;
        FitPage();
        Hide();
    }

    internal void Open(IReadOnlyList<UiLogEntry> entries, Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        SetEntries(entries);
        Open(theme);
    }

    internal void SetEntries(IReadOnlyList<UiLogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (!IsNodeReady()) throw new InvalidOperationException("Add the logbook to the tree before opening it.");
        ValidateEntries(entries);
        RebuildIndex(entries);
        ConnectIndexFocus();
    }

    internal void Open(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (!IsNodeReady()) throw new InvalidOperationException("Add the logbook to the tree before opening it.");
        if (Theme != theme) Theme = theme;
        Show();
        ShowIndex();
    }

    internal bool GoBack()
    {
        if (!IsVisibleInTree() || !_detail.Visible) return false;
        ShowIndex();
        return true;
    }

    private static void ValidateEntries(IReadOnlyList<UiLogEntry> entries)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (UiLogEntry entry in entries)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Id);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Title);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Source);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Time);
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Body);
            if (!ids.Add(entry.Id))
                throw new ArgumentException($"Duplicate logbook entry ID: {entry.Id}", nameof(entries));
        }
    }

    private void RebuildIndex(IReadOnlyList<UiLogEntry> entries)
    {
        foreach (var row in _entryRows)
        {
            _rows.RemoveChild(row.Button);
            row.Button.QueueFree();
        }
        _entryRows.Clear();
        foreach (UiLogEntry entry in entries)
        {
            var row = AddEntryRow(entry);
            row.Pressed += () => ShowEntry(entry);
            row.FocusEntered += () => _lastFocusedId = entry.Id;
            _entryRows.Add((entry.Id, row));
        }
        _empty.Visible = entries.Count == 0;
    }

    private void ShowIndex()
    {
        if (_detail.Visible) ConnectIndexBack();
        _detail.Hide();
        _index.Show();
        _back.Text = UiText.Label("UI_LOGBOOK_BACK_PAUSE");
        foreach (var row in _entryRows)
        {
            if (row.Id != _lastFocusedId) continue;
            row.Button.GrabFocus();
            return;
        }
        (_entryRows.Count == 0 ? _back : _entryRows[0].Button).GrabFocus();
    }

    private void ShowEntry(UiLogEntry entry)
    {
        _lastFocusedId = entry.Id;
        _index.Hide();
        _back.Text = UiText.Label("UI_LOGBOOK_BACK_INDEX");
        _entryTitle.Text = entry.Title;
        _entrySource.Text = entry.Source;
        _entryTime.Text = entry.Time;
        _entryBody.Text = entry.Body;
        _entryArt.Texture = entry.Art;
        _entryArt.Visible = entry.Art != null;
        _detail.AccessibilityName = entry.Title;
        _detail.ScrollVertical = 0;
        FitArt();
        _detail.Show();
        SetNeighbors(_detail, _back, _back);
        SetNeighbors(_back, _detail, _detail);
        _detail.FocusNeighborRight = _detail.GetPathTo(_back);
        _back.FocusNeighborLeft = _back.GetPathTo(_detail);
        _detail.GrabFocus();
    }

    private void ConnectIndexFocus()
    {
        ConnectIndexBack();
        for (int i = 0; i < _entryRows.Count; i++)
        {
            var previous = i == 0 ? _back : _entryRows[i - 1].Button;
            var next = i == _entryRows.Count - 1 ? _back : _entryRows[i + 1].Button;
            SetNeighbors(_entryRows[i].Button, previous, next);
        }
    }

    private void ConnectIndexBack() => SetNeighbors(_back,
        _entryRows.Count == 0 ? _back : _entryRows[^1].Button,
        _entryRows.Count == 0 ? _back : _entryRows[0].Button);

    private static void SetNeighbors(Control current, Control previous, Control next)
    {
        NodePath previousPath = current.GetPathTo(previous);
        NodePath nextPath = current.GetPathTo(next);
        current.FocusPrevious = current.FocusNeighborTop = previousPath;
        current.FocusNext = current.FocusNeighborBottom = nextPath;
        current.FocusNeighborLeft = current.FocusNeighborRight = current.GetPathTo(current);
    }

    private void ScrollDetail(InputEvent input)
    {
        int step = _entryBody.GetThemeFontSize("font_size") * 2;
        if (input.IsActionPressed("ui_up", allowEcho: true) && _detail.ScrollVertical > 0) _detail.ScrollVertical -= step;
        else if (input.IsActionPressed("ui_down", allowEcho: true)) _detail.ScrollVertical += step;
        else return;
        _detail.AcceptEvent();
    }

    private void OnBackPressed()
    {
        if (!GoBack()) BackRequested?.Invoke();
    }
}
