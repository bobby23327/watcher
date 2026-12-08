using Godot;

internal partial class WatchLogbook
{
    private const float PageWidthFraction = 0.78f;
    private const float PageHeightFraction = 0.80f;
    private const float MaxPageWidth = 1080f;
    private const float TwoColumnWidth = 680f;
    private const int PagePadding = 34;
    private const int BodyGap = 28;
    private const int ScrollGutter = 14;
    private const int RowHeight = 62;
    private static readonly StringName TitleType = "SeaInkLogbookTitle";
    private static readonly StringName EntryType = "SeaInkLogbookEntry";
    private static readonly StringName ReadingType = "SeaInkLogbookBody";
    private static readonly StringName MetadataType = "SeaInkLogbookMetadata";
    private static readonly StringName TimeType = "SeaInkLogbookTime";
    private static readonly InkThemePalette Palette = InkThemePalette.Abyssal;

    private PanelContainer _sheet;
    private VBoxContainer _pageContent;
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
        _pageContent = new VBoxContainer { Name = "PageContent" };
        _pageContent.AddThemeConstantOverride("separation", 18);
        _sheet.AddChild(_pageContent);
        BuildHeader(_pageContent);
        BuildIndex(_pageContent);
        BuildDetail(_pageContent);
    }

    private void BuildHeader(VBoxContainer page)
    {
        var header = new HBoxContainer();
        page.AddChild(header);
        var title = AddLabel(header, "UI_LOGBOOK", TitleType, InkUiTheme.EnamelWhite);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _back = new Button
        {
            Name = "Back", ThemeTypeVariation = "SeaInkOption", CustomMinimumSize = new(144, 44),
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        _back.Pressed += OnBackPressed;
        header.AddChild(_back);
        page.AddChild(new ColorRect
        {
            Color = Palette.BorderFocused with { A = 0.45f }, CustomMinimumSize = new(0, 1), MouseFilter = MouseFilterEnum.Ignore
        });
    }

    private void BuildIndex(VBoxContainer page)
    {
        _index = AddScroll(page, "EntryIndex");
        _index.FollowFocus = true;
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 8);
        _index.AddChild(_rows);
        _empty = AddLabel(_rows, "UI_LOGBOOK_EMPTY", ReadingType, Palette.TextMuted);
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
        _entryTitle = AddLabel(article, "", EntryType, InkUiTheme.EnamelWhite);
        _entryTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var metadata = new HBoxContainer();
        metadata.AddThemeConstantOverride("separation", 22);
        article.AddChild(metadata);
        _entrySource = AddLabel(metadata, "", MetadataType, Palette.AccentBright);
        _entryTime = AddLabel(metadata, "", TimeType, Palette.TextMuted);
        BuildReading(article);
    }

    private void BuildReading(VBoxContainer article)
    {
        _reading = new BoxContainer();
        _reading.AddThemeConstantOverride("separation", BodyGap);
        article.AddChild(_reading);
        _entryBody = AddLabel(_reading, "", ReadingType, Palette.TextPrimary);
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
        row.AddThemeStyleboxOverride("normal", RowBox(Palette.SurfaceFill with { A = 0.65f }, Palette.Border with { A = 0.45f }, leftWidth: 1));
        row.AddThemeStyleboxOverride("hover", RowBox(Palette.SurfaceHover, Palette.BorderFocused, leftWidth: 3));
        row.AddThemeStyleboxOverride("pressed", RowBox(Palette.Accent.Darkened(0.32f), Palette.AccentBright, leftWidth: 4));
        row.AddThemeStyleboxOverride("focus", RowBox(Palette.SurfaceHover.Lightened(0.08f), Palette.AccentBright, leftWidth: 4));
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
        fields.OffsetLeft = 20;
        fields.OffsetRight = -20;
        var title = AddLabel(fields, entry.Title, ReadingType, Palette.TextPrimary);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var source = AddLabel(fields, entry.Source, MetadataType, Palette.AccentBright);
        source.VerticalAlignment = VerticalAlignment.Center;
        var time = AddLabel(fields, entry.Time, TimeType, Palette.TextMuted);
        time.VerticalAlignment = VerticalAlignment.Center;
    }

    private void FitPage()
    {
        var pageSize = new Vector2(Mathf.Min(MaxPageWidth, Size.X * PageWidthFraction), Size.Y * PageHeightFraction);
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

    private static Label AddLabel(Control parent, string text, StringName variant, Color color)
    {
        var label = new Label { Text = text, ThemeTypeVariation = variant, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);
        return label;
    }

    private static StyleBoxEmpty PageStyle() => new()
    {
        ContentMarginLeft = PagePadding, ContentMarginRight = PagePadding,
        ContentMarginTop = PagePadding, ContentMarginBottom = PagePadding
    };

    private static StyleBoxFlat RowBox(Color fill, Color border, int leftWidth)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border, AntiAliasing = true };
        box.SetBorderWidthAll(1);
        box.BorderWidthLeft = leftWidth;
        box.SetCornerRadiusAll(4);
        return box;
    }
}
