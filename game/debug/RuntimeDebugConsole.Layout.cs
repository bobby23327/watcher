using Godot;
using System;
using System.Collections.Generic;

public partial class RuntimeDebugConsole
{
    private readonly record struct SearchEntry(Page Page, Control Target, string Caption, string Keywords);
    private static readonly Page[] Pages = Enum.GetValues<Page>();
    private static readonly Color DockBackground = new(0.047f, 0.075f, 0.092f, 0.98f);
    private static readonly Color DockBorder = new(0.28f, 0.38f, 0.42f);
    private static readonly Color HeadingColor = new(0.93f, 0.82f, 0.62f);
    private static readonly Color MutedText = new(0.73f, 0.83f, 0.87f);
    private static readonly Color ErrorColor = new(1f, 0.72f, 0.57f);
    private const int OverlayLayer = 20;
    private const int DockWidth = 456;
    private const int DockInset = 14;
    private const int PanelPadding = 13;
    private const int RowGap = 8;
    private const int HeaderSize = 22;
    private const int FieldWidth = 105;
    private const int TabColumns = 3;

    private PanelContainer _dock, _flightStrip;
    private Label _actionStatus, _loadingStatus;
    private LineEdit _search;
    private ScrollContainer _scroll;
    private VBoxContainer _pageStack, _results;
    private bool _searching;
    private readonly Dictionary<Page, VBoxContainer> _contents = new();
    private readonly Dictionary<Page, Button> _tabs = new();
    private readonly List<MenuButton> _menus = new();
    private readonly List<SearchEntry> _searchIndex = new();

    private void BuildLayout()
    {
        Layer = OverlayLayer;
        _dock = new PanelContainer { Name = "ConsoleDock" };
        _dock.AddThemeStyleboxOverride("panel", DockStyle());
        AddChild(_dock);
        _dock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        _dock.OffsetLeft = -DockWidth - DockInset;
        _dock.OffsetRight = -DockInset;
        _dock.OffsetTop = DockInset;
        _dock.OffsetBottom = -DockInset;

        var stack = AddColumn(_dock);
        BuildHeader(stack);
        BuildTabs(stack);
        BuildContentArea(stack);
        _actionStatus = AddReading(stack, "ActionStatus");
        _actionStatus.Hide();
        BuildFlightStrip();
    }

    private void BuildHeader(VBoxContainer stack)
    {
        var header = AddRow(stack);
        var title = new Label { Text = "调试控制台", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        title.AddThemeFontSizeOverride("font_size", HeaderSize);
        title.AddThemeColorOverride("font_color", HeadingColor);
        header.AddChild(title);
        var close = AddButton(header, "CloseConsole", "关闭", () => CloseRequested?.Invoke());
        close.TooltipText = "关闭控制台  Esc / `";
        _search = new LineEdit { Name = "Search", PlaceholderText = "搜索参数、操作或机位", ClearButtonEnabled = true };
        _search.TextChanged += Search;
        _search.TextSubmitted += JumpToSearchResult;
        stack.AddChild(_search);
        _loadingStatus = AddReading(stack, "LoadingStatus");
        _loadingStatus.Text = LoadingMessage;
    }

    private void BuildTabs(VBoxContainer stack)
    {
        var grid = new GridContainer { Columns = TabColumns };
        stack.AddChild(grid);
        foreach (Page page in Pages)
        {
            var tab = AddButton(grid, page + "Tab", PageTitle(page), () => SelectPage(page));
            tab.ToggleMode = true;
            tab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _tabs.Add(page, tab);
        }
    }

    private void BuildContentArea(VBoxContainer stack)
    {
        _scroll = new ScrollContainer
        {
            Name = "ConsoleScroll",
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        stack.AddChild(_scroll);
        _pageStack = AddColumn(_scroll);
        _pageStack.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _results = AddColumn(_pageStack);
        _results.Name = "SearchResults";
    }

    private void BuildFlightStrip()
    {
        _flightStrip = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _flightStrip.AddThemeStyleboxOverride("panel", DockStyle());
        AddChild(_flightStrip);
        _flightStrip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        _flightStrip.OffsetTop = DockInset;
        _flightStrip.GrowHorizontal = Control.GrowDirection.Both;
        _flightStrip.AddChild(new Label
        {
            Name = "FlightHint",
            Text = "自由飞行   WASD 移动   空格 / Q 升降   Shift 加速   ` 面板   Esc 返回",
            MouseFilter = Control.MouseFilterEnum.Ignore
        });
    }

    private static StyleBoxFlat DockStyle() => new()
    {
        BgColor = DockBackground,
        BorderColor = DockBorder,
        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
        CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        ContentMarginLeft = PanelPadding, ContentMarginRight = PanelPadding,
        ContentMarginTop = PanelPadding, ContentMarginBottom = PanelPadding
    };

    private VBoxContainer CreatePage(Page page)
    {
        var body = AddColumn(_pageStack);
        body.Name = page + "Page";
        _contents.Add(page, body);
        return body;
    }

    private void SelectPage(Page page)
    {
        if (!_contents.ContainsKey(page)) throw new ArgumentOutOfRangeException(nameof(page));
        while (TryDismissPopup()) { }
        _page = page;
        if (_searching) _search.Text = string.Empty;
        _searching = false;
        _scroll.ScrollVertical = 0;
        UpdateContent();
        RefreshCurrentPage();
    }

    private void UpdateContent()
    {
        _loadingStatus.Visible = _loading;
        _results.Visible = _searching;
        foreach (Page page in Pages)
        {
            _tabs[page].SetPressedNoSignal(!_searching && _page == page);
            _contents[page].Visible = !_searching && _page == page && (!_loading || page == Page.Diagnostics);
        }
        if (_searching) RebuildResults(_search.Text.Trim());
    }

    private void Search(string text)
    {
        _searching = !string.IsNullOrWhiteSpace(text);
        _scroll.ScrollVertical = 0;
        UpdateContent();
        if (!_searching) RefreshCurrentPage();
    }

    private void JumpToSearchResult(string text)
    {
        if (!_searching) return;
        foreach (var entry in _searchIndex)
        {
            if (!Matches(entry, text.Trim())) continue;
            Navigate(entry);
            return;
        }
    }

    private void RebuildResults(string query)
    {
        foreach (Node child in _results.GetChildren())
        {
            _results.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var entry in _searchIndex)
        {
            if (!Matches(entry, query)) continue;
            var result = AddButton(_results, "", $"{PageTitle(entry.Page)}  ›  {entry.Caption}", () => Navigate(entry));
            result.Alignment = HorizontalAlignment.Left;
        }
        if (_results.GetChildCount() == 0)
            AddReading(_results, "").Text = "没有匹配项";
    }

    private bool Matches(SearchEntry entry, string query) =>
        (!_loading || entry.Page == Page.Diagnostics) &&
        entry.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void Navigate(SearchEntry entry)
    {
        SelectPage(entry.Page);
        Callable.From(() =>
        {
            if (!IsInstanceValid(this) || !IsInsideTree() || !entry.Target.IsVisibleInTree()) return;
            _scroll.EnsureControlVisible(entry.Target);
            if (entry.Target.FocusMode != Control.FocusModeEnum.None) entry.Target.GrabFocus();
        }).CallDeferred();
    }

    private void Index(Page page, Control target, string caption, string keywords) =>
        _searchIndex.Add(new(page, target, caption, $"{PageTitle(page)} {caption} {keywords}"));

    private static string PageTitle(Page page) => page switch
    {
        Page.Weather => "天气",
        Page.Time => "时钟与灯光",
        Page.Sea => "海况",
        Page.Render => "渲染",
        Page.Camera => "镜头",
        Page.Diagnostics => "诊断",
        _ => throw new ArgumentOutOfRangeException(nameof(page), page, "Unknown debug page.")
    };

    private static VBoxContainer AddColumn(Control parent)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", RowGap);
        parent.AddChild(column);
        return column;
    }

    private static HBoxContainer AddRow(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", RowGap);
        parent.AddChild(row);
        return row;
    }

    private static Button AddButton(Control parent, string name, string text, Action action)
    {
        var button = new Button { Text = text };
        if (name.Length > 0) button.Name = name;
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private static Label AddReading(Control parent, string name)
    {
        var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        if (name.Length > 0) label.Name = name;
        label.AddThemeColorOverride("font_color", MutedText);
        parent.AddChild(label);
        return label;
    }

    private static void SetLabel(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private static void SetButtonText(Button button, string text)
    {
        if (button.Text != text) button.Text = text;
    }

    private static SpinBox AddNumber(VBoxContainer parent, string name, string title, string suffix,
        double maximum, double step)
    {
        var row = AddRow(parent);
        row.AddChild(new Label { Text = title, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        var field = new SpinBox
        {
            Name = name,
            MaxValue = maximum,
            Step = step,
            Suffix = suffix,
            CustomMinimumSize = new Vector2(FieldWidth, 0)
        };
        row.AddChild(field);
        return field;
    }

    private static HSlider AddSlider(VBoxContainer parent, string name)
    {
        var slider = new HSlider { Name = name, Scrollable = false };
        parent.AddChild(slider);
        return slider;
    }

    private void BindQuantity(SpinBox number, HSlider slider, Action<double> apply, Func<double, string> describe)
    {
        number.Share(slider);
        bool dragging = false;
        slider.DragStarted += () => dragging = true;
        slider.DragEnded += changed =>
        {
            dragging = false;
            if (changed && CanApply()) ShowAction(describe(number.Value));
        };
        number.ValueChanged += value =>
        {
            if (!CanApply()) return;
            if (!double.IsFinite(value) || value < number.MinValue || value > number.MaxValue)
            {
                ShowAction($"请输入 {number.MinValue:0.##}–{number.MaxValue:0.##} 范围内的数值", failed: true);
                return;
            }
            apply(value);
            if (!dragging) ShowAction(describe(value));
        };
    }

    private static void SetNumber(SpinBox number, double value)
    {
        if (!number.GetLineEdit().IsEditing() && !Mathf.IsEqualApprox(number.Value, value))
            number.SetValueNoSignal(value);
    }
}
