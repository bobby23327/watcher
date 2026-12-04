using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static DebugConsoleControls;

public partial class RuntimeDebugConsole
{
    internal const string ThemePath = "res://game/debug/debug_console.tres";
    private const int OverlayLayer = 20;
    private const int DockInset = 12;
    private const int MinimumDockWidth = 366;
    private const int MaximumDockWidth = 500;
    private const float DockFraction = 1f / 3f;
    private const int TitleSize = 22;
    private const int TabHeight = 30;
    private const int CloseWidth = 32;

    private PanelContainer _dock, _flightStrip;
    private Label _actionStatus, _loadingStatus, _placeStatus, _sourceStatus;
    private LineEdit _search;
    private HBoxContainer _pageTabs;
    private ScrollContainer _scroll;
    private VBoxContainer _pageStack, _results;
    private readonly Dictionary<DebugPanelGroup, Button> _groupTabs = new();
    private readonly Dictionary<DebugPanelId, Button> _panelTabs = new();
    private readonly Dictionary<DebugPanelGroup, DebugPanelDefinition> _lastPanel = new();

    private bool Searching => !string.IsNullOrWhiteSpace(_search.Text);

    private void BuildLayout()
    {
        Layer = OverlayLayer;
        var theme = GD.Load<Theme>(ThemePath)
            ?? throw new InvalidOperationException($"Missing console theme at {ThemePath}.");
        _dock = new PanelContainer { Name = "ConsoleDock", Theme = theme };
        AddChild(_dock);
        _dock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        _dock.GrowHorizontal = Control.GrowDirection.Begin;
        _dock.OffsetTop = DockInset;
        _dock.OffsetBottom = -DockInset;
        var stack = AddColumn(_dock);
        BuildHeader(stack);
        BuildTabs(stack);
        BuildContentArea(stack);
        _actionStatus = AddReading(stack, "ActionStatus", wrap: true);
        _actionStatus.Hide();
        BuildFlightStrip(theme);
    }

    private void FitDock()
    {
        float viewportWidth = _viewport.GetVisibleRect().Size.X;
        float width = Mathf.Min(Mathf.Max(0, viewportWidth - 2 * DockInset),
            Mathf.Clamp(viewportWidth * DockFraction, MinimumDockWidth, MaximumDockWidth));
        _dock.OffsetRight = -DockInset;
        _dock.OffsetLeft = -DockInset - width;
    }

    private void BuildHeader(VBoxContainer stack)
    {
        var header = AddRow(stack);
        var title = AddReading(header, "", "调试控制台", "DebugHeading");
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.AddThemeFontSizeOverride("font_size", TitleSize);
        var close = AddButton(header, "CloseConsole", "×", () => CloseRequested?.Invoke());
        close.ThemeTypeVariation = "DebugTab";
        close.CustomMinimumSize = new(CloseWidth, TabHeight);
        close.TooltipText = "收起面板  Esc / `";
        var context = AddRow(stack);
        _placeStatus = AddReading(context, "ConsoleContext");
        _placeStatus.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _placeStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _sourceStatus = AddReading(context, "WeatherSource", variant: "DebugAccent");
        BuildSearch(stack);
        _loadingStatus = AddReading(stack, "LoadingStatus", LoadingMessage, "DebugWarning");
    }

    private void BuildSearch(VBoxContainer stack)
    {
        var row = AddRow(stack);
        _search = new LineEdit
        {
            Name = "Search", PlaceholderText = "搜索参数、操作或机位", ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _search.TextChanged += Search;
        _search.TextSubmitted += JumpToFirstResult;
        _search.GuiInput += MoveToSearchResults;
        row.AddChild(_search);
        AddReading(row, "SearchShortcut", "Ctrl+K").SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
    }

    private void BuildTabs(VBoxContainer stack)
    {
        var groups = AddRow(stack);
        _pageTabs = AddRow(stack);
        foreach (var group in _definitions.Values.GroupBy(panel => panel.Group))
        {
            var first = group.First();
            _lastPanel.Add(group.Key, first);
            var groupButton = AddTab(groups, group.Key + "Tab", GroupTitle(group.Key),
                () => SelectPanel(_lastPanel[group.Key]));
            _groupTabs.Add(group.Key, groupButton);
            if (group.Count() == 1) continue;
            foreach (var page in group)
            {
                var tab = AddTab(_pageTabs, page.Id.Value + "Tab", page.Title, () => SelectPanel(page));
                _panelTabs.Add(page.Id, tab);
            }
        }
    }

    private static Button AddTab(Control parent, string name, string title, Action choose)
    {
        var tab = AddButton(parent, name, title, choose);
        tab.ThemeTypeVariation = "DebugTab";
        tab.CustomMinimumSize = new(0, TabHeight);
        tab.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        tab.ToggleMode = true;
        tab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return tab;
    }

    private void BuildContentArea(VBoxContainer stack)
    {
        _scroll = new ScrollContainer
        {
            Name = "ConsoleScroll", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true
        };
        stack.AddChild(_scroll);
        _pageStack = AddColumn(_scroll);
        _pageStack.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _results = AddColumn(_pageStack);
        _results.Name = "SearchResults";
    }

    private void BuildFlightStrip(Theme theme)
    {
        _flightStrip = new PanelContainer { Theme = theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_flightStrip);
        _flightStrip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _flightStrip.OffsetTop = DockInset;
        _flightStrip.GrowHorizontal = Control.GrowDirection.Both;
        AddReading(_flightStrip, "FlightHint", "自由飞行   WASD 移动   空格 / Q 升降   滚轮 ↑/↓ 调速   Shift 加速   ` 面板   F6 / Esc 就地退出", "Label");
    }

    private void RefreshHeader()
    {
        SetLabel(_placeStatus, $"{_state.CameraTitle()}  ·  岛时 {FormatClock(_state.Clock.MinuteOfDay)}");
        bool overridden = _state.Weather.HasAirOverrides;
        string source = _state.Weather.ControlMode switch
        {
            WeatherControlMode.Automatic => "自动天气",
            WeatherControlMode.Directed => "编排天气",
            WeatherControlMode.PresetPreview => "预设预览",
            _ => throw new ArgumentOutOfRangeException(nameof(_state.Weather.ControlMode))
        };
        _sourceStatus.ThemeTypeVariation = overridden ? "DebugWarning" : "DebugAccent";
        SetLabel(_sourceStatus, overridden ? $"{source} · 手动覆盖" : source);
    }

    private void SelectPanel(DebugPanelDefinition panel)
    {
        DismissPagePopups();
        _selected = panel;
        _lastPanel[panel.Group] = panel;
        ClearSearch();
        _scroll.ScrollVertical = 0;
        UpdateContent();
        Refresh();
    }

    private void UpdateContent()
    {
        bool searching = Searching;
        _loadingStatus.Visible = _loading;
        _results.Visible = searching;
        UpdateTabs(searching);
        SwitchActive(!searching && Available(_selected) ? GetOrBuild(_selected) : null);
        if (searching) RebuildResults(_search.Text.Trim());
    }

    private void UpdateTabs(bool searching)
    {
        foreach (var (group, tab) in _groupTabs)
            tab.SetPressedNoSignal(!searching && _selected.Group == group);
        bool showSubtabs = false;
        foreach (var (page, tab) in _panelTabs)
        {
            tab.Visible = !searching && _definitions[page].Group == _selected.Group;
            tab.SetPressedNoSignal(!searching && _selected.Id == page);
            showSubtabs |= tab.Visible;
        }
        _pageTabs.Visible = showSubtabs;
    }

    private static string GroupTitle(DebugPanelGroup group) => group switch
    {
        DebugPanelGroup.Environment => "环境",
        DebugPanelGroup.Render => "渲染",
        DebugPanelGroup.Camera => "镜头",
        DebugPanelGroup.Diagnostics => "诊断",
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "Unknown debug group.")
    };
}
