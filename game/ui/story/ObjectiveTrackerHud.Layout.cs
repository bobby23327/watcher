#nullable enable
using Godot;

internal sealed partial class ObjectiveTrackerHud
{
    private const float Left = 48f, Top = 42f;
    private const float MaxContentWidth = 380f, ViewportWidthFraction = 0.36f;
    private const float PrimaryTextX = 24f, SubItemTextX = 38f;
    private const float PrimaryMarkerX = 13f, SubItemMarkerX = 27f;
    private const float GroupGap = 7f, RowGap = 3f;
    private const int PrimaryFontSize = 20, SubItemFontSize = 16;
    private const float CompletedTextOpacity = 0.62f;
    private static readonly Vector2 ContentOrigin = new(Left, Top);
    private static readonly Color OutlineInk = new(0.015f, 0.035f, 0.055f, 0.92f);
    private static readonly Color ShadowInk = new(0f, 0.015f, 0.03f, 0.72f);

    private Control? _content;
    private Label _primaryLabel = null!;
    private readonly Label[] _subItemLabels = new Label[MaxSubItems];
    private LabelSettings _primaryStyle = null!;
    private LabelSettings _subItemStyle = null!;
    private ObjectiveInkMarks _marks = null!;
    private int _scaledPrimarySize = PrimaryFontSize, _scaledSubItemSize = SubItemFontSize;
    private float _shownOpacity = 1f;
    private Vector2 _shownOffset;

    private void BuildVisuals()
    {
        _content = new Control { Name = "Objective", MouseFilter = MouseFilterEnum.Ignore, Position = ContentOrigin };
        AddChild(_content);
        _primaryStyle = MakeLabelStyle(InkUiTheme.CreateEmphasisFont(glyphSpacing: 1), _scaledPrimarySize, InkUiTheme.EnamelWhite);
        _subItemStyle = MakeLabelStyle(InkUiTheme.CreateBodyFont(glyphSpacing: 0), _scaledSubItemSize, InkThemePalette.Abyssal.TextPrimary);
        var emptyStyle = new StyleBoxEmpty();
        _primaryLabel = AddLabel(_content, "Primary", _primaryStyle, emptyStyle);
        for (int i = 0; i < MaxSubItems; i++)
            _subItemLabels[i] = AddLabel(_content, $"SubItem{i + 1}", _subItemStyle, emptyStyle);
        _marks = new ObjectiveInkMarks { Name = "InkMarks", MouseFilter = MouseFilterEnum.Ignore };
        _content.AddChild(_marks);
    }

    private static LabelSettings MakeLabelStyle(FontVariation font, int size, Color color) => new()
    {
        Font = font,
        FontSize = size,
        FontColor = color,
        OutlineSize = 2,
        OutlineColor = OutlineInk,
        ShadowSize = 4,
        ShadowOffset = new Vector2(0f, 2f),
        ShadowColor = ShadowInk,
        LineSpacing = 2f,
        ParagraphSpacing = 0f,
    };

    private static Label AddLabel(Control parent, string name, LabelSettings settings, StyleBoxEmpty emptyStyle)
    {
        var label = new Label
        {
            Name = name, LabelSettings = settings, MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left, Visible = false,
        };
        label.AddThemeStyleboxOverride("normal", emptyStyle);
        parent.AddChild(label);
        return label;
    }

    private void ApplyFontSizes(UiPreferences preferences)
    {
        int primarySize = preferences.ScaleFontSize(PrimaryFontSize);
        int subItemSize = preferences.ScaleFontSize(SubItemFontSize);
        if (_scaledPrimarySize == primarySize && _scaledSubItemSize == subItemSize) return;
        _scaledPrimarySize = primarySize;
        _scaledSubItemSize = subItemSize;
        if (_content == null) return;
        _primaryStyle.FontSize = primarySize;
        _subItemStyle.FontSize = subItemSize;
        LayoutContent();
    }

    private void RefreshContent()
    {
        if (_content == null) return;
        _primaryLabel.Visible = HasObjective;
        _primaryLabel.Text = _current.Text;
        for (int i = 0; i < MaxSubItems; i++)
        {
            bool shown = i < _current.Count;
            _subItemLabels[i].Visible = shown;
            _subItemLabels[i].Text = shown ? _current.Items[i].Text : string.Empty;
            float alpha = shown ? Mathf.Lerp(1f, CompletedTextOpacity, StrikeProgress(_subItemStrikeElapsed[i])) : 1f;
            _subItemLabels[i].SelfModulate = Colors.White with { A = alpha };
        }
        if (HasObjective) LayoutContent();
        else _marks.ClearLayout();
    }

    private void LayoutContent()
    {
        if (_content == null || !HasObjective) return;
        float viewportWidth = Size.X > 1f ? Size.X : GetViewportRect().Size.X;
        float width = viewportWidth > 1f
            ? Mathf.Floor(Mathf.Min(MaxContentWidth, viewportWidth * ViewportWidthFraction))
            : MaxContentWidth;
        _marks.BeginLayout(_current.StrikeLines);
        float bottom = LayoutRow(_primaryLabel, 0, new Vector2(PrimaryTextX, 0f), width, PrimaryMarkerX);
        for (int i = 0; i < _current.Count; i++)
        {
            float top = bottom + (i == 0 ? GroupGap : RowGap);
            bottom = LayoutRow(_subItemLabels[i], i + 1, new Vector2(SubItemTextX, top), width, SubItemMarkerX);
        }
        _marks.FinishLayout(_current.Count + 1, bottom);
        _marks.FlushRedraw();
    }

    private float LayoutRow(Label label, int row, Vector2 origin, float width, float markerX)
    {
        float labelWidth = Mathf.Max(1f, width - origin.X);
        if (label.Size.X != labelWidth) label.Size = new Vector2(labelWidth, label.Size.Y);
        float height = Mathf.Ceil(label.GetMinimumSize().Y);
        label.Size = new Vector2(labelWidth, height);
        label.Position = origin;
        int start = _marks.NextLine;
        float length = CacheStrikeLines(label, origin);
        float markerY = _marks.NextLine > start ? _marks.LineStartY(start) : origin.Y + label.GetLineHeight(0) * 0.5f;
        _marks.SetRow(row, new Vector2(markerX, markerY), start, length);
        return origin.Y + height;
    }

    private float CacheStrikeLines(Label label, Vector2 origin)
    {
        // Merge glyphs whose vertical centers stay within one line band so mixed Latin/CJK fallback fonts share one crisp stroke.
        Rect2 line = default;
        float length = 0f;
        float sameLineTolerance = Mathf.Max(4f, label.GetLineHeight(0) * 0.45f);
        int characterCount = label.GetTotalCharacterCount();
        for (int i = 0; i < characterCount; i++)
        {
            Rect2 glyph = label.GetCharacterBounds(i);
            if (glyph.Size.X <= 0f) continue;
            if (line.Size.X > 0f && Mathf.Abs(glyph.GetCenter().Y - line.GetCenter().Y) > sameLineTolerance)
            {
                length += CacheStrikeLine(line, origin);
                line = default;
            }
            line = line.Size.X > 0f ? line.Merge(glyph) : glyph;
        }
        if (line.Size.X > 0f) length += CacheStrikeLine(line, origin);
        return length;
    }

    private float CacheStrikeLine(Rect2 line, Vector2 origin)
    {
        var start = new Vector2(line.Position.X, line.GetCenter().Y) + origin;
        _marks.AddLine(new(start, line.Size.X));
        return line.Size.X;
    }

    private void SyncVisuals()
    {
        if (_content == null) return;
        float opacity = VisualOpacity;
        float pulse = PulseStrength;
        float strike = PrimaryStrikeProgress;
        Vector2 offset = MotionOffset(opacity, pulse);
        if (_shownOpacity != opacity)
        {
            _content.Modulate = Colors.White with { A = opacity };
            _shownOpacity = opacity;
        }
        if (_shownOffset != offset)
        {
            _content.Position = ContentOrigin + offset;
            _shownOffset = offset;
        }
        if (!HasObjective) return;
        _marks.SetAccent(CurrentPhase == DisplayPhase.Entering ? 1f - opacity : 0f, InCompletion ? strike : pulse);
        _marks.SetStrikeProgress(0, strike);
        for (int i = 0; i < _current.Count; i++) SyncSubItemVisual(i);
        _marks.FlushRedraw();
    }

    private void SyncSubItemVisual(int index)
    {
        float progress = StrikeProgress(_subItemStrikeElapsed[index]);
        if (!_marks.SetStrikeProgress(index + 1, progress)) return;
        float opacity = Mathf.Lerp(1f, CompletedTextOpacity, progress);
        _subItemLabels[index].SelfModulate = Colors.White with { A = opacity };
    }

    private Vector2 MotionOffset(float opacity, float pulse)
    {
        if (!_animate) return Vector2.Zero;
        return CurrentPhase switch
        {
            DisplayPhase.Entering => new Vector2(-EnterTravel * (1f - opacity), 0f),
            DisplayPhase.Exiting => new Vector2(0f, -ExitTravel * (1f - opacity)),
            DisplayPhase.Active => new Vector2(PulseTravel * pulse, 0f),
            _ => Vector2.Zero,
        };
    }
}
