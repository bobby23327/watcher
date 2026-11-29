using Godot;

internal partial class WatchLogbook
{
    private const float PageFraction = 0.86f;
    private const float MaxPageWidth = 1140f;
    private const float TwoColumnWidth = 730f;
    private const int PagePadding = 34;
    private const int BodyGap = 28;
    private const int ScrollGutter = 14;
    private const int RowHeight = 60;
    private const int TitleSize = 36;
    private const int EntryTitleSize = 29;
    private const int ReadingSize = 23;
    private const int MetadataSize = 18;
    private static readonly Color Paper = new("#dce2de");
    private static readonly Color Muted = new("#aabbb9");
    private static readonly Color Brass = new("#dbb684");
    private static readonly Color Ink = new("#111d23fa");
    private static readonly Color Rule = new("#516665");

    private PanelContainer _sheet;
    private Button _back;
    private ScrollContainer _index, _detail;
    private VBoxContainer _rows;
    private BoxContainer _reading;
    private Label _empty, _entryTitle, _entrySource, _entryTime, _entryBody;
    private TextureRect _entryArt;

    private void BuildPage()
    {
        _sheet = new PanelContainer { Name = "LogbookPage", MouseFilter = MouseFilterEnum.Stop };
        _sheet.AddThemeStyleboxOverride("panel", PageStyle());
        AddChild(_sheet);
        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 18);
        _sheet.AddChild(page);
        BuildHeader(page);
        BuildIndex(page);
        BuildDetail(page);
    }

    private void BuildHeader(VBoxContainer page)
    {
        var header = new HBoxContainer();
        page.AddChild(header);
        var title = AddLabel(header, UiText.Label("UI_LOGBOOK"), TitleSize, Paper);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _back = new Button
        {
            Name = "Back", ThemeTypeVariation = "SeaInkOption", CustomMinimumSize = new(132, 43),
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        _back.Pressed += OnBackPressed;
        header.AddChild(_back);
        page.AddChild(new ColorRect
        {
            Color = Rule, CustomMinimumSize = new(0, 1), MouseFilter = MouseFilterEnum.Ignore
        });
    }

    private void BuildIndex(VBoxContainer page)
    {
        _index = AddScroll(page, "EntryIndex");
        _index.FollowFocus = true;
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 0);
        _index.AddChild(_rows);
        _empty = AddLabel(_rows, UiText.Label("UI_LOGBOOK_EMPTY"), ReadingSize, Muted);
        _empty.CustomMinimumSize = new(0, RowHeight);
    }

    private void BuildDetail(VBoxContainer page)
    {
        _detail = AddScroll(page, "EntryDetail");
        _detail.FocusMode = FocusModeEnum.All;
        _detail.GuiInput += ScrollDetail;
        _detail.Hide();
        var article = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        article.AddThemeConstantOverride("separation", 16);
        _detail.AddChild(article);
        _entryTitle = AddLabel(article, "", EntryTitleSize, Paper);
        _entryTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var metadata = new HBoxContainer();
        metadata.AddThemeConstantOverride("separation", 22);
        article.AddChild(metadata);
        _entrySource = AddLabel(metadata, "", MetadataSize, Brass);
        _entryTime = AddLabel(metadata, "", MetadataSize, Muted);
        _entryTime.ThemeTypeVariation = "SeaInkTelemetry";
        BuildReading(article);
    }

    private void BuildReading(VBoxContainer article)
    {
        _reading = new BoxContainer();
        _reading.AddThemeConstantOverride("separation", BodyGap);
        article.AddChild(_reading);
        _entryBody = AddLabel(_reading, "", ReadingSize, Paper);
        _entryBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _entryBody.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _entryBody.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _entryBody.AddThemeConstantOverride("line_spacing", 8);
        _entryArt = new TextureRect
        {
            Name = "Illustration", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkBegin,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _reading.AddChild(_entryArt);
    }

    private Button AddEntryRow(UiLogEntry entry)
    {
        var row = new Button
        {
            AccessibilityName = entry.Title, AccessibilityDescription = $"{entry.Source}，{entry.Time}",
            CustomMinimumSize = new(0, RowHeight), MouseDefaultCursorShape = CursorShape.PointingHand
        };
        row.AddThemeStyleboxOverride("normal", RowRule(Colors.Transparent, Rule));
        row.AddThemeStyleboxOverride("hover", RowRule(new("#223337"), Brass));
        row.AddThemeStyleboxOverride("pressed", RowRule(new("#293d40"), Brass));
        row.AddThemeStyleboxOverride("focus", new StyleBoxFlat
        {
            DrawCenter = false, BorderColor = Brass, BorderWidthLeft = 3
        });
        _rows.AddChild(row);
        AddRowFields(row, entry);
        return row;
    }

    private static void AddRowFields(Button row, UiLogEntry entry)
    {
        var fields = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        fields.AddThemeConstantOverride("separation", 22);
        row.AddChild(fields);
        fields.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        fields.OffsetLeft = 18;
        fields.OffsetRight = -18;
        var title = AddLabel(fields, entry.Title, ReadingSize, Paper);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddLabel(fields, entry.Source, MetadataSize, Muted);
        AddLabel(fields, entry.Time, MetadataSize, Muted).ThemeTypeVariation = "SeaInkTelemetry";
    }

    private void FitPage()
    {
        var pageSize = new Vector2(Mathf.Min(MaxPageWidth, Size.X * PageFraction), Size.Y * PageFraction);
        _sheet.Size = pageSize;
        _sheet.Position = (Size - _sheet.Size) * 0.5f;
        FitArt();
    }

    private void FitArt()
    {
        float contentWidth = _sheet.Size.X - 2f * PagePadding - ScrollGutter;
        _reading.Vertical = contentWidth < TwoColumnWidth;
        if (_entryArt.Texture == null) return;
        float artWidth = _reading.Vertical ? contentWidth : (contentWidth - BodyGap) * 0.5f;
        Vector2 artSize = _entryArt.Texture.GetSize();
        _entryArt.CustomMinimumSize = new(0, Mathf.Max(0f, artWidth) * artSize.Y / artSize.X);
    }

    private static ScrollContainer AddScroll(Control page, string name)
    {
        var scroll = new ScrollContainer
        {
            Name = name, SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        page.AddChild(scroll);
        return scroll;
    }

    private static Label AddLabel(Control parent, string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);
        return label;
    }

    private static StyleBoxFlat PageStyle() => new()
    {
        BgColor = Ink, BorderColor = Rule, BorderWidthTop = 1, BorderWidthBottom = 1,
        ContentMarginLeft = PagePadding, ContentMarginRight = PagePadding,
        ContentMarginTop = PagePadding, ContentMarginBottom = PagePadding
    };

    private static StyleBoxFlat RowRule(Color color, Color rule) =>
        new() { BgColor = color, BorderColor = rule, BorderWidthBottom = 1 };
}
