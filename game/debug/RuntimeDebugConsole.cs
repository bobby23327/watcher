using Godot;
using System;
using System.Collections.Generic;

public partial class RuntimeDebugConsole : CanvasLayer
{
    internal enum Page { Weather, Time, Sea, Render, Camera, Diagnostics }
    private enum Presentation { Hidden, Panel, Flight }

    private const double RefreshInterval = 0.25;
    private const string LoadingMessage = "正在恢复航程，诊断可用";
    private IslandVisit _visit;
    private RuntimeDebugLog _log;
    private Func<DebugPatrolStatus> _readStatus;
    private Page _page = Page.Weather;
    private Presentation _presentation;
    private double _untilRefresh;
    private bool _loading;

    internal event Action CloseRequested;
    internal event Action FlightRequested;
    internal event Action PlayerViewRequested;
    internal event Action<ObservationPoint> ViewpointRequested;

    internal void Bind(IslandVisit visit, RuntimeDebugLog log, IReadOnlyList<ObservationPoint> points,
        Func<DebugPatrolStatus> readStatus)
    {
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(readStatus);
        if (_visit != null || !IsInsideTree() || !visit.IsNodeReady())
            throw new InvalidOperationException("Bind the console once both the visit and console are in the scene tree.");
        _visit = visit;
        _log = log;
        _readStatus = readStatus;
        BuildLayout();
        BuildWeather(CreatePage(Page.Weather));
        BuildTime(CreatePage(Page.Time));
        BuildSea(CreatePage(Page.Sea));
        BuildRender(CreatePage(Page.Render));
        BuildCamera(CreatePage(Page.Camera), points);
        BuildDiagnostics(CreatePage(Page.Diagnostics));
        HideConsole();
    }

    internal void ShowPanel(Page? page = null)
    {
        SetPresentation(Presentation.Panel);
        UpdateLoading();
        if (page.HasValue)
        {
            SelectPage(page.Value);
        }
        else
        {
            UpdateContent();
            RefreshCurrentPage();
        }
        _untilRefresh = RefreshInterval;
    }

    internal void ShowFlightHint() => SetPresentation(Presentation.Flight);

    internal void HideConsole() => SetPresentation(Presentation.Hidden);

    private void SetPresentation(Presentation presentation)
    {
        if (_dock == null) throw new InvalidOperationException("The debug console must be bound before use.");
        if (presentation != Presentation.Panel)
        {
            while (TryDismissPopup()) { }
            ReleaseDockFocus();
        }
        _presentation = presentation;
        _dock.Visible = presentation == Presentation.Panel;
        _flightStrip.Visible = presentation == Presentation.Flight;
        Visible = presentation != Presentation.Hidden;
        SetProcess(presentation == Presentation.Panel);
    }

    private void ReleaseDockFocus()
    {
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus != null && _dock.IsAncestorOf(focus))
            focus.ReleaseFocus();
    }

    internal bool TryDismissPopup()
    {
        foreach (var menu in _menus)
        {
            var popup = menu.GetPopup();
            if (!popup.Visible) continue;
            popup.Hide();
            return true;
        }
        return _oilPaint.TryDismissPopup() || _diagnostics.TryDismissPopup() || CloseDaylightEditor();
    }

    public override void _Process(double delta)
    {
        if (_presentation != Presentation.Panel) return;
        _untilRefresh -= delta;
        if (_untilRefresh > 0) return;
        _untilRefresh = RefreshInterval;
        UpdateLoading();
        RefreshCurrentPage();
    }

    private void UpdateLoading()
    {
        bool loading = _readStatus().Loading;
        if (loading == _loading) return;
        _loading = loading;
        if (loading)
            while (TryDismissPopup()) { }
        _oilPaint.SetEditingEnabled(!loading);
        UpdateContent();
    }

    private void RefreshCurrentPage()
    {
        if (_searching || _loading && _page != Page.Diagnostics) return;
        switch (_page)
        {
            case Page.Weather: RefreshWeather(); break;
            case Page.Time: RefreshTime(); break;
            case Page.Sea: RefreshSea(); break;
            case Page.Render: RefreshRender(); break;
            case Page.Camera: RefreshCamera(); break;
            case Page.Diagnostics: _diagnostics.Refresh(); break;
            default: throw new ArgumentOutOfRangeException(nameof(_page));
        }
    }

    private bool CanApply()
    {
        if (_presentation != Presentation.Panel || !IsInsideTree()) return false;
        if (!_readStatus().Loading) return true;
        ShowAction(LoadingMessage, failed: true);
        return false;
    }

    private void ApplyAction(string message, Action apply)
    {
        if (!CanApply()) return;
        apply();
        ShowAction(message);
    }

    private void ShowAction(string message, bool failed = false)
    {
        _actionStatus.AddThemeColorOverride("font_color", failed ? ErrorColor : MutedText);
        SetLabel(_actionStatus, message);
        _actionStatus.Visible = message.Length != 0;
        _log.RecordAction(message, failed);
    }
}
