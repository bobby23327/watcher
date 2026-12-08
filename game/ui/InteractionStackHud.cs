using Godot;
using System;
using System.Globalization;

internal readonly record struct PatrolInteractionStackView(int Count, int SelectedIndex, bool Selecting,
    string PreviousLabel = null, string SelectedLabel = null, string NextLabel = null)
{
    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(Count);
        if (SelectedIndex < 0 || SelectedIndex >= Math.Max(Count, 1))
            throw new ArgumentOutOfRangeException(nameof(SelectedIndex), SelectedIndex, "The option must be in the stack.");
    }
}

internal partial class InteractionStackHud : Control
{
    private const float MorphSeconds = .16f;
    private const float CountSeconds = .13f;
    private const float OptionsSeconds = .16f;
    private const float PointRadius = 2.2f, PointOutline = 1.2f;
    private const float SmallestHandScale = .28f, SmallestPointScale = .74f, TransientPointGain = 2f;
    private const float HandOutline = 1.5f, HandCuffWidth = 1.3f;
    private const float CountTop = 13f, CountWidth = 88f, CountTravel = 9f;
    private const float OptionWidth = 360f, OptionGap = 4f, LineHeightPerFontPixel = 1.55f;
    private const float NeighborOpacity = .68f, HintOpacity = .90f, PreviousRevealStart = .66f;
    private const int CountFontSize = 14, OptionFontSize = 16, TextOutline = 2;
    private static readonly StringName FontSize = "font_size", FontColor = "font_color", OutlineSize = "outline_size";
    private static readonly StringName OutlineColor = "font_outline_color";
    private static readonly Color Ink = new(0.02f, 0.055f, 0.085f);
    private static readonly Color Paper = InkThemePalette.Abyssal.TextPrimary;
    private static readonly Color Accent = InkThemePalette.Abyssal.Accent;
    private static readonly Color Highlight = InkThemePalette.Abyssal.AccentBright;
    private static readonly Vector2[] HandOutlinePoints =
    [
        new(-3f, -8f), new(-2f, -9f), new(-.6f, -8.9f), new(.3f, -7.8f), new(.3f, -3.4f),
        new(1.5f, -4.1f), new(2.6f, -3.7f), new(3f, -2.6f), new(4.2f, -3f), new(5.1f, -2f),
        new(6.1f, -1.9f), new(7f, -.8f), new(7f, 2.1f), new(6.1f, 4.1f), new(4.6f, 6f),
        new(4.6f, 7.6f), new(-2f, 7.6f), new(-2f, 6f), new(-6.9f, .4f), new(-6.9f, -1.2f),
        new(-5.6f, -1.7f), new(-4.7f, -1.2f), new(-3f, .1f),
    ];

    private readonly record struct CountReadout(int Total, int Position)
    {
        internal string Text => Position == 0 ? Total.ToString(CultureInfo.InvariantCulture) :
            string.Create(CultureInfo.InvariantCulture, $"{Position}/{Total}");
    }

    private sealed class CountLabel(Label label)
    {
        internal Label Label { get; } = label;
        internal CountReadout Value;
        internal float Progress, Offset;
    }

    private InkModalController _stackInk;
    private Control _stackBacking;
    private Control _point, _hand;
    private CountLabel _firstCount, _secondCount;
    private Label _previousOption, _selectedOption, _nextOption;
    private string _previousText, _selectedText, _nextText;
    private CountReadout _readout;
    private float _handProgress, _optionsProgress;
    private float _countLineHeight = CountFontSize * LineHeightPerFontPixel;
    private float _optionLineHeight = OptionFontSize * LineHeightPerFontPixel;
    private float _textScale = UiPreferences.DefaultTextScale;
    private float _inkOpacity = 1f;
    private InkQualityTier _inkQuality = InkQualityTier.Balanced;
    private bool _motion = true, _reduceFlashes, _pointEnabled, _selecting, _inkVisible;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _stackInk = new InkModalController { Name = "StackInk" };
        AddChild(_stackInk);
        _stackInk.Configure(InkModalConfig.HudPrompt, null, animateContentOffset: false);
        _stackInk.Closed += UpdateVisibility;
        _stackBacking = new Control { Name = "StackBacking", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_stackBacking);

        _point = AddGlyph("ReticleDot", DrawPoint);
        _hand = AddGlyph("Hand", DrawHand);
        var counts = new Control { Name = "Counts", Position = new(0f, CountTop), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(counts);
        _firstCount = new(AddLabel(counts, "First", CountWidth, CountFontSize, "SeaInkTelemetry"));
        _secondCount = new(AddLabel(counts, "Second", CountWidth, CountFontSize, "SeaInkTelemetry"));
        _previousOption = AddLabel(this, "PreviousOption", OptionWidth, OptionFontSize);
        _selectedOption = AddLabel(this, "SelectedOption", OptionWidth, OptionFontSize);
        _nextOption = AddLabel(this, "NextOption", OptionWidth, OptionFontSize);
        Reset();
    }

    private Control AddGlyph(string name, Action<Control> draw)
    {
        var glyph = new Control { Name = name, MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        glyph.Draw += () => draw(glyph);
        AddChild(glyph);
        return glyph;
    }

    private static void DrawPoint(Control glyph)
    {
        glyph.DrawCircle(Vector2.Zero, PointRadius + PointOutline, Ink, antialiased: true);
        glyph.DrawCircle(Vector2.Zero, PointRadius, Paper, antialiased: true);
    }

    private static void DrawHand(Control glyph)
    {
        glyph.DrawColoredPolygon(HandOutlinePoints, Paper);
        glyph.DrawPolyline(HandOutlinePoints, Ink, HandOutline, antialiased: true);
        glyph.DrawLine(HandOutlinePoints[^1], HandOutlinePoints[0], Ink, HandOutline, antialiased: true);
        glyph.DrawLine(new(-1.3f, 5.85f), new(4.2f, 5.85f), Highlight, HandCuffWidth, antialiased: true);
    }

    private static Label AddLabel(Control parent, string name, float width, int fontSize, string theme = null)
    {
        var label = new Label
        {
            Name = name,
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            Visible = false,
        };
        if (theme != null) label.ThemeTypeVariation = theme;
        label.AddThemeColorOverride(FontColor, Colors.White);
        label.AddThemeColorOverride(OutlineColor, Ink);
        label.AddThemeConstantOverride(OutlineSize, TextOutline);
        parent.AddChild(label);
        ResizeLabel(label, width, fontSize);
        return label;
    }

    private static void ResizeLabel(Label label, float width, int fontSize)
    {
        label.AddThemeFontSizeOverride(FontSize, fontSize);
        label.Size = new(width, fontSize * LineHeightPerFontPixel);
    }

    internal void SetInkQuality(InkQualityTier quality)
    {
        _inkQuality = quality;
        _stackInk?.SetQuality(quality);
    }

    internal void SetWind(Vector2 wind, float gale) => _stackInk?.SetWind(wind, gale);

    internal void Apply(UiPreferences preferences)
    {
        _pointEnabled = preferences.CenterPoint;
        _motion = preferences.AnimateInterface;
        _inkOpacity = preferences.InkOpacity;
        _reduceFlashes = preferences.ReduceFlashes;
        _stackInk?.SetAppearance(_inkOpacity * 0.72f, !_motion, _reduceFlashes);
        if (_textScale == preferences.TextScale) return;
        _textScale = preferences.TextScale;
        int countSize = preferences.ScaleFontSize(CountFontSize), optionSize = preferences.ScaleFontSize(OptionFontSize);
        _countLineHeight = countSize * LineHeightPerFontPixel;
        _optionLineHeight = optionSize * LineHeightPerFontPixel;
        ResizeLabel(_firstCount.Label, CountWidth, countSize);
        ResizeLabel(_secondCount.Label, CountWidth, countSize);
        ResizeLabel(_previousOption, OptionWidth, optionSize);
        ResizeLabel(_selectedOption, OptionWidth, optionSize);
        ResizeLabel(_nextOption, OptionWidth, optionSize);
        if (_inkVisible) SyncInkBacking();
    }

    internal void Present(bool enabled, PatrolInteractionStackView view, string hint)
    {
        if (!enabled)
        {
            Reset();
            return;
        }
        _selecting = view.Selecting && view.Count > 1;
        ChangeReadout(new(view.Count, _selecting ? view.SelectedIndex + 1 : 0));
        if (view.Count > 0)
            ChangeText(_selectedOption, ref _selectedText, _selecting ? view.SelectedLabel : hint);
        else
            ChangeText(_selectedOption, ref _selectedText, null);
        if (_selecting)
        {
            ChangeText(_previousOption, ref _previousText, view.PreviousLabel);
            ChangeText(_nextOption, ref _nextText, view.NextLabel);
        }
        Advance(0f);
    }

    private void Reset()
    {
        Hide();
        SetProcess(false);
        _readout = default;
        _selecting = false;
        _firstCount.Progress = _secondCount.Progress = 0f;
        _handProgress = _optionsProgress = 0f;
        _inkVisible = false;
        _stackInk?.ResetImmediate();
    }

    private void ChangeReadout(CountReadout value)
    {
        if (_readout == value) return;
        _readout = value;
        if (value.Total == 0 || _firstCount.Value == value || _secondCount.Value == value) return;
        var replacement = _firstCount.Progress <= _secondCount.Progress ? _firstCount : _secondCount;
        replacement.Progress = 0f;
        replacement.Value = value;
        replacement.Label.Text = value.Text;
    }

    private static void ChangeText(Label label, ref string shown, string text)
    {
        if (shown == text) return;
        shown = text;
        label.Text = text ?? string.Empty;
    }

    public override void _Process(double delta) => Advance((float)delta);

    private void Advance(float elapsed)
    {
        float handTarget = _readout.Total > 0 ? 1f : 0f;
        float optionTarget = _selecting ? 1f : 0f;
        _handProgress = Step(_handProgress, handTarget, elapsed, MorphSeconds);
        _optionsProgress = Step(_optionsProgress, optionTarget, elapsed, OptionsSeconds);
        bool firstMoving = AdvanceCount(_firstCount, elapsed), secondMoving = AdvanceCount(_secondCount, elapsed);
        bool moving = _handProgress != handTarget || _optionsProgress != optionTarget || firstMoving || secondMoving;
        PresentGlyphs();
        PresentOptions();
        SyncInkBacking();
        SetProcess(moving);
        UpdateVisibility();
    }

    private void UpdateVisibility() =>
        Visible = _pointEnabled || _readout.Total > 0 || IsProcessing() ||
            (_stackInk != null && _stackInk.Phase != InkModalPhase.Dormant);

    private void SyncInkBacking()
    {
        bool showBacking = _readout.Total > 0 && !string.IsNullOrEmpty(_selectedText);
        if (!showBacking)
        {
            if (!_inkVisible) return;
            _inkVisible = false;
            if (_motion) _stackInk.CloseModal();
            else _stackInk.ResetImmediate();
            return;
        }
        float selection = Ease(_optionsProgress);
        float rows = Mathf.Lerp(1f, 3f, selection);
        float top = CountTop + _countLineHeight + OptionGap;
        float centerY = top + _optionLineHeight * rows * 0.5f;
        // Frost ink shader adds +14px padding on all sides, so keep the logical target box tight to the glyphs.
        float height = Mathf.Max(8f, _optionLineHeight * rows - 10f);
        float singleWidth = MeasurePromptWidth(_selectedText);
        float width = singleWidth;
        if (selection > 0.001f)
        {
            float stackWidth = Mathf.Max(singleWidth, Mathf.Max(MeasurePromptWidth(_previousText), MeasurePromptWidth(_nextText)));
            width = Mathf.Lerp(singleWidth, stackWidth, selection);
        }
        _stackBacking.Position = new(-width * 0.5f, centerY - height * 0.5f);
        _stackBacking.Size = new(width, height);
        if (_inkVisible) return;
        _inkVisible = true;
        _stackInk.SetQuality(_inkQuality);
        _stackInk.SetAppearance(_inkOpacity * 0.72f, !_motion, _reduceFlashes);
        _stackInk.OpenModal(_stackBacking, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
    }

    private float MeasurePromptWidth(string text)
    {
        if (string.IsNullOrEmpty(text)) return 24f;
        var font = _selectedOption.GetThemeFont("font");
        if (font == null) return 64f;
        int fontSize = _selectedOption.GetThemeFontSize("font_size");
        float measured = font.GetStringSize(text, fontSize: fontSize).X;
        return Mathf.Clamp(Mathf.Ceil(measured) + 4f, 24f, OptionWidth);
    }

    private float Step(float current, float target, float elapsed, float duration) =>
        _motion ? Mathf.MoveToward(current, target, elapsed / duration) : target;

    private bool AdvanceCount(CountLabel count, float elapsed)
    {
        bool active = _readout.Total > 0 && _readout == count.Value;
        float target = active ? 1f : 0f;
        float progress = Step(count.Progress, target, elapsed, CountSeconds);
        if (active && count.Progress == 0f) count.Offset = CountTravel;
        if (count.Progress != target)
            count.Offset = Mathf.Lerp(count.Offset, active ? 0f : -CountTravel,
                (progress - count.Progress) / (target - count.Progress));
        count.Progress = progress;
        count.Label.Position = new(-CountWidth * .5f, count.Offset);
        Fade(count.Label, Paper, Ease(progress));
        return progress != target;
    }

    private void PresentGlyphs()
    {
        float hand = Ease(_handProgress);
        float point = _pointEnabled ? 1f - hand : TransientPointGain * hand * (1f - hand);
        _point.Scale = Vector2.One * Mathf.Lerp(1f, SmallestPointScale, hand);
        _hand.Scale = Vector2.One * Mathf.Lerp(SmallestHandScale, 1f, hand);
        Fade(_point, Colors.White, point);
        Fade(_hand, Colors.White, hand);
    }

    private void PresentOptions()
    {
        float hand = Ease(_handProgress), selection = Ease(_optionsProgress);
        float top = CountTop + _countLineHeight + OptionGap;
        float selectedTop = top + _optionLineHeight * selection;
        float previous = Mathf.SmoothStep(PreviousRevealStart, 1f, _optionsProgress);
        PositionOption(_previousOption, _previousText, top, Paper, NeighborOpacity * previous);
        PositionOption(_selectedOption, _selectedText, selectedTop, Paper.Lerp(Highlight, selection),
            Mathf.Lerp(HintOpacity, 1f, selection) * hand);
        PositionOption(_nextOption, _nextText, selectedTop + _optionLineHeight, Paper, NeighborOpacity * selection);
    }

    private static void PositionOption(Label label, string text, float top, Color color, float alpha)
    {
        label.Position = new(-OptionWidth * .5f, top);
        Fade(label, color, string.IsNullOrEmpty(text) ? 0f : alpha);
    }

    private static void Fade(CanvasItem item, Color color, float alpha)
    {
        item.Visible = alpha > 0f;
        if (alpha > 0f) item.Modulate = new Color(color, alpha);
    }

    private static float Ease(float t) => Mathf.SmoothStep(0f, 1f, t);
}
