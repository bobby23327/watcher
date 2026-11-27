using Godot;
using System;
using System.Linq;
using static DebugConsoleControls;

public partial class RuntimeDebugConsole
{
    private void ClearSearch() => _search.Text = string.Empty;

    private void Search(string text)
    {
        DismissPagePopups();
        _scroll.ScrollVertical = 0;
        UpdateContent();
        if (!Searching) _active?.Refresh();
    }

    private void RebuildResults(string query)
    {
        foreach (Node child in _results.GetChildren())
        {
            _results.RemoveChild(child);
            child.QueueFree();
        }
        var matches = from panel in _definitions.Values
                      where Available(panel)
                      from entry in panel.SearchEntries
                      let path = PanelPath(panel)
                      let rank = SearchRank(entry, path, query)
                      where rank >= 0
                      orderby rank
                      select (panel, entry, path);
        foreach (var (panel, entry, path) in matches)
        {
            var result = AddButton(_results, "", $"{path}  ›  {entry.Title}", () => Navigate(panel, entry));
            result.Alignment = HorizontalAlignment.Left;
            result.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            result.TooltipText = result.Text;
        }
        if (_results.GetChildCount() == 0) AddReading(_results, "", "没有匹配项");
    }

    private static int SearchRank(DebugSearchEntry entry, string path, string query)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (entry.Title.Equals(query, comparison)) return 0;
        if (entry.Title.StartsWith(query, comparison)) return 1;
        if (entry.Title.Contains(query, comparison)) return 2;
        return entry.Aliases.Contains(query, comparison) || path.Contains(query, comparison) ? 3 : -1;
    }

    private static string PanelPath(DebugPanelDefinition panel)
    {
        string group = GroupTitle(panel.Group);
        return group == panel.Title ? group : $"{group}  ›  {panel.Title}";
    }

    private void JumpToFirstResult(string text)
    {
        if (Searching && _results.GetChildCount() > 0 && _results.GetChild(0) is Button result)
            result.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private void MoveToSearchResults(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, PhysicalKeycode: Key.Down } ||
            !Searching || _results.GetChildCount() == 0 || _results.GetChild(0) is not Button result) return;
        result.GrabFocus();
        _search.AcceptEvent();
    }

    private void Navigate(DebugPanelDefinition panel, DebugSearchEntry entry)
    {
        SelectPanel(panel);
        RevealControl(entry.Target);
    }

    internal void RevealControl(string targetName)
    {
        if (_active == null) return;
        var body = _active.Body;
        var target = body.FindChild(targetName, recursive: true, owned: false) as Control
            ?? throw new InvalidOperationException($"Panel '{_selected.Id.Value}' has no control named '{targetName}'.");
        for (Node parent = target.GetParent(); parent != body; parent = parent.GetParent())
            if (parent is DebugFoldout foldout) foldout.Expand();
        Callable.From(() => RevealTarget(body, target)).CallDeferred();
    }

    private void RevealTarget(VBoxContainer body, Control target)
    {
        if (!IsInstanceValid(this) || _active?.Body != body || !IsInstanceValid(target) || !target.IsVisibleInTree()) return;
        _scroll.EnsureControlVisible(target);
        var focus = target is SpinBox spin ? spin.GetLineEdit() : target;
        if (focus.FocusMode != Control.FocusModeEnum.None) focus.GrabFocus();
    }
}
