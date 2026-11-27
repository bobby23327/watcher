using Godot;
using System;
using System.Collections.Generic;
using static DebugConsoleControls;

public partial class RuntimeDebugConsole : CanvasLayer
{
    private enum Presentation { Hidden, Panel, Flight }

    private const double RefreshInterval = 0.25;
    private const string LoadingMessage = "航程正在恢复，可查看诊断";
    private DebugConsoleState _state;
    private Viewport _viewport;
    private RuntimeDebugLog _log;
    private Dictionary<DebugPanelId, DebugPanelDefinition> _definitions;
    private readonly Dictionary<DebugPanelId, DebugPanelView> _views = new();
    private DebugPanelDefinition _selected;
    private DebugPanelView _active;
    private Presentation _presentation;
    private double _untilRefresh;
    private bool _loading;

    internal event Action CloseRequested;

    internal void Bind(DebugConsoleState state, RuntimeDebugLog log,
        Func<DebugPanelActions, IReadOnlyList<DebugPanelDefinition>> registerPanels)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(registerPanels);
        ArgumentNullException.ThrowIfNull(state.IsLoading);
        ArgumentNullException.ThrowIfNull(state.CameraTitle);
        ArgumentNullException.ThrowIfNull(state.Clock);
        ArgumentNullException.ThrowIfNull(state.Weather);
        if (_state != null || !IsInsideTree() || !state.Clock.IsNodeReady() || !state.Weather.IsNodeReady())
            throw new InvalidOperationException("Bind the console once the clock and weather are ready.");
        _state = state;
        _viewport = GetViewport();
        _log = log;
        var actions = new DebugPanelActions(CanApply, ShowAction);
        var panels = registerPanels(actions);
        _definitions = CreateRegistry(panels);
        _selected = panels[0];
        BuildLayout();
        HideConsole();
    }

    private static Dictionary<DebugPanelId, DebugPanelDefinition> CreateRegistry(IReadOnlyList<DebugPanelDefinition> panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        if (panels.Count == 0) throw new ArgumentException("The console needs at least one panel.", nameof(panels));
        var registry = new Dictionary<DebugPanelId, DebugPanelDefinition>(panels.Count);
        foreach (var panel in panels)
        {
            ArgumentNullException.ThrowIfNull(panel);
            ArgumentException.ThrowIfNullOrWhiteSpace(panel.Id.Value);
            ArgumentException.ThrowIfNullOrWhiteSpace(panel.Title);
            ArgumentNullException.ThrowIfNull(panel.Build);
            ArgumentNullException.ThrowIfNull(panel.SearchEntries);
            registry.Add(panel.Id, panel);
        }
        return registry;
    }

    internal void ShowPanel(DebugPanelId? page = null)
    {
        SetPresentation(Presentation.Panel);
        _loading = _state.IsLoading();
        if (page.HasValue)
        {
            SelectPanel(_definitions[page.Value]);
            return;
        }
        UpdateContent();
        Refresh();
    }

    internal void ShowFlightHint() => SetPresentation(Presentation.Flight);

    internal void HideConsole() => SetPresentation(Presentation.Hidden);

    private void SetPresentation(Presentation presentation)
    {
        if (_dock == null) throw new InvalidOperationException("The debug console must be bound before use.");
        bool panel = presentation == Presentation.Panel;
        bool wasPanel = _presentation == Presentation.Panel;
        if (wasPanel && !panel)
        {
            DismissPagePopups();
            SwitchActive(null);
            ClearSearch();
            ReleaseDockFocus();
            _viewport.SizeChanged -= FitDock;
        }
        _presentation = presentation;
        _dock.Visible = panel;
        _flightStrip.Visible = presentation == Presentation.Flight;
        Visible = presentation != Presentation.Hidden;
        SetProcess(panel);
        if (panel && !wasPanel)
        {
            _viewport.SizeChanged += FitDock;
            FitDock();
        }
    }

    public override void _ExitTree()
    {
        if (_presentation == Presentation.Panel) _viewport.SizeChanged -= FitDock;
        SwitchActive(null);
        _presentation = Presentation.Hidden;
        SetProcess(false);
    }

    internal void FocusSearch()
    {
        _search.GrabFocus();
        _search.SelectAll();
    }

    private void ReleaseDockFocus()
    {
        var focus = _viewport.GuiGetFocusOwner();
        if (focus != null && _dock.IsAncestorOf(focus)) focus.ReleaseFocus();
    }

    internal bool TryDismissOverlay()
    {
        if (_active?.DismissPopup?.Invoke() == true) return true;
        if (!Searching) return false;
        ClearSearch();
        UpdateContent();
        _active?.Refresh();
        FocusSearch();
        return true;
    }

    private void DismissPagePopups()
    {
        while (_active?.DismissPopup?.Invoke() == true) { }
    }

    public override void _Process(double delta)
    {
        if (_presentation != Presentation.Panel) return;
        _untilRefresh -= delta;
        if (_untilRefresh > 0) return;
        bool loading = _state.IsLoading();
        if (loading != _loading)
        {
            DismissPagePopups();
            _loading = loading;
            UpdateContent();
        }
        Refresh();
    }

    private void Refresh()
    {
        _untilRefresh = RefreshInterval;
        RefreshHeader();
        _active?.Refresh();
    }

    private bool Available(DebugPanelDefinition panel) => !_loading || panel.Access == DebugPanelAccess.DuringRestore;

    private void SwitchActive(DebugPanelView view)
    {
        if (_active == view) return;
        if (_active != null)
        {
            _active.SetActive?.Invoke(false);
            _active.Body.Hide();
        }
        _active = view;
        if (_active != null)
        {
            _active.Body.Show();
            _active.SetActive?.Invoke(true);
        }
    }

    private DebugPanelView GetOrBuild(DebugPanelDefinition definition)
    {
        if (_views.TryGetValue(definition.Id, out var existing)) return existing;
        var body = AddColumn(_pageStack);
        body.Name = definition.Id.Value + "Page";
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        try
        {
            var view = definition.Build(body);
            if (view?.Body != body || view.Refresh == null)
                throw new InvalidOperationException($"Panel '{definition.Id.Value}' returned invalid content.");
            _views.Add(definition.Id, view);
            return view;
        }
        catch
        {
            body.Free();
            throw;
        }
    }

    private bool CanApply()
    {
        if (_presentation != Presentation.Panel || !IsInsideTree()) return false;
        if (!_state.IsLoading()) return true;
        ShowAction(LoadingMessage, failed: true);
        return false;
    }

    private void ShowAction(string message, bool failed)
    {
        if (_presentation == Presentation.Panel) RefreshHeader();
        _actionStatus.ThemeTypeVariation = failed ? "DebugWarning" : "DebugSecondary";
        SetLabel(_actionStatus, message);
        _actionStatus.Show();
        _log.RecordAction(message, failed);
    }
}
