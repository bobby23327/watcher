using Godot;
using System;

internal partial class NarrativeOverlay
{
    private const int CaptionFontSize = 24;
    private const int SpeakerFontSize = 17;
    private const int SideTagFontSize = 13;
    private const int SideBodyFontSize = 19;
    private const float BottomInset = 105f;
    private const float MaximumTextWidth = 760f;
    private const float HorizontalPadding = 28f;
    private const float VerticalPadding = 16f;
    private const float SignalGap = 10f;
    private const float SignalLineGap = 6f;

    // Upper-right side notification dock (clear of bottom captions, bottom-left health, and viewport right margin).
    private const float SideRightInset = 56f;
    private const float SideTopInset = 96f;
    private const float SideMaxTextWidth = 330f;
    private const float SideMinTextWidth = 176f;
    private const float SidePadLeft = 18f;
    private const float SidePadRight = 20f;
    private const float SidePadY = 12f;
    private const float SideAccentWidth = 3f;
    private const float SideAccentGap = 12f;
    private const float SideHeaderGap = 4f;

    private static readonly Vector2 SignalSize = new(34f, 18f);
    private static readonly Vector2 ContentPadding = new(HorizontalPadding, VerticalPadding);
    private static readonly InkThemePalette Palette = InkThemePalette.Abyssal;
    private static readonly InkThemePalette FrostPalette = InkThemePalette.Frost;

    private InkModalController _ink;
    private Control _message;
    private Control _backingFrame;
    private Control _signal;
    private Label _voice, _body;
    private Vector2 _bodyOrigin;

    private InkModalController _sideInk;
    private Control _sideBacking;
    private Control _sideCard;
    private ColorRect _sideAccent;
    private Label _sideHeader, _sideBody;
    private Vector2 _sideRestPosition;

    private void BuildVisuals()
    {
        // Bottom radio subtitle channel (preserves Message/Speaker & Message/Text paths).
        _ink = new InkModalController { Name = "CaptionInk" };
        AddChild(_ink);

        _backingFrame = new Control { Name = "BackingFrame", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_backingFrame);

        _message = new Control { Name = "Message", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_message);

        _signal = new Control { Name = "RadioSignal", MouseFilter = MouseFilterEnum.Ignore, Size = SignalSize };
        _signal.Draw += DrawSignalMeter;
        _message.AddChild(_signal);

        _voice = AddMessageLabel(_message, "Speaker", Palette.AccentBright, HorizontalAlignment.Center);
        _voice.AddThemeFontSizeOverride("font_size", SpeakerFontSize);
        _body = AddMessageLabel(_message, "Text", Palette.TextPrimary, HorizontalAlignment.Center);

        // Upper-right side notice channel for tasks, hints, and logbook discoveries.
        _sideInk = new InkModalController { Name = "SideNoticeInk" };
        AddChild(_sideInk);

        _sideBacking = new Control { Name = "SideNoticeBacking", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_sideBacking);

        _sideCard = new Control { Name = "SideNotice", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_sideCard);

        _sideAccent = new ColorRect { Name = "AccentBar", MouseFilter = MouseFilterEnum.Ignore, Color = Palette.AccentBright };
        _sideCard.AddChild(_sideAccent);

        _sideHeader = AddMessageLabel(_sideCard, "Header", Palette.AccentBright, HorizontalAlignment.Left);
        _sideHeader.ThemeTypeVariation = "SeaInkTelemetry";
        _sideHeader.AddThemeFontSizeOverride("font_size", SideTagFontSize);

        _sideBody = AddMessageLabel(_sideCard, "Body", Palette.TextPrimary, HorizontalAlignment.Left);
        _sideBody.AddThemeFontSizeOverride("font_size", SideBodyFontSize);
    }

    private void LayoutAll()
    {
        if (_captionShown) LayoutCaption();
        if (_sideShown) LayoutSideNotice();
    }

    private void ShowCaptionContent()
    {
        _body.Text = _caption ?? string.Empty;
        _body.AddThemeFontSizeOverride("font_size", _captionAppearance.ScaleFontSize(CaptionFontSize));
        _signal.Visible = _voice.Visible = _captionAppearance.ShowSpeaker;
        if (_voice.Visible)
        {
            _voice.Text = _speaker ?? string.Empty;
            _voice.AddThemeFontSizeOverride("font_size", _captionAppearance.ScaleFontSize(SpeakerFontSize));
            _signal.QueueRedraw();
        }
        LayoutCaption();
    }

    private void LayoutCaption()
    {
        if (!_captionShown) return;
        float widthLimit = Mathf.Clamp(Size.X - 2f * (HorizontalPadding + 40f), SignalSize.X + SignalGap + 1f, MaximumTextWidth);
        Vector2 bodySize = FitLabel(_body, widthLimit);
        Vector2 header = _voice.Visible ? LayoutSignal(widthLimit) : Vector2.Zero;
        float width = Mathf.Max(bodySize.X, header.X);
        float height = bodySize.Y + header.Y;
        _message.Size = new(width, height);
        _message.Position = new((Size.X - width) * 0.5f, Size.Y - BottomInset - height);
        _backingFrame.Position = _message.Position - ContentPadding;
        _backingFrame.Size = _message.Size + ContentPadding * 2f;
        _bodyOrigin = new((width - bodySize.X) * 0.5f, header.Y);
        if (_voice.Visible) CenterSignal(width, header.X);
        _ink?.RefreshContentRestPosition();
        UpdateTextDrift();
    }

    private void ShowSideNoticeContent()
    {
        if (_activeSideNotice is not { } notice) return;
        var palette = notice.Kind == SideNoticeKind.LogEntry ? FrostPalette : Palette;
        _sideAccent.Color = palette.AccentBright;
        _sideHeader.Text = SideTagLabel(notice.Kind);
        _sideHeader.AddThemeFontSizeOverride("font_size", _sideTagFontSize);
        _sideHeader.AddThemeColorOverride("font_color", palette.AccentBright);
        _sideBody.Text = notice.Text;
        _sideBody.AddThemeFontSizeOverride("font_size", _sideBodyFontSize);
        _sideBody.AddThemeColorOverride("font_color", palette.TextPrimary);
        LayoutSideNotice();
    }

    private void LayoutSideNotice()
    {
        if (!_sideShown) return;
        float available = Mathf.Max(SideMinTextWidth, Size.X * 0.38f - (SidePadLeft + SidePadRight + SideAccentWidth + SideAccentGap));
        float widthLimit = Mathf.Min(SideMaxTextWidth, available);
        Vector2 tagSize = FitLabel(_sideHeader, widthLimit);
        Vector2 bodySize = FitLabel(_sideBody, widthLimit);
        float textWidth = Mathf.Max(SideMinTextWidth, Mathf.Max(tagSize.X, bodySize.X));
        float textHeight = tagSize.Y + SideHeaderGap + bodySize.Y;

        float contentLeft = SideAccentWidth + SideAccentGap;
        float cardWidth = contentLeft + textWidth;
        float cardHeight = textHeight;

        _sideCard.Size = new(cardWidth, cardHeight);
        _sideAccent.Position = new(0f, 2f);
        _sideAccent.Size = new(SideAccentWidth, Mathf.Max(14f, cardHeight - 4f));
        _sideHeader.Position = new(contentLeft, 0f);
        _sideBody.Position = new(contentLeft, tagSize.Y + SideHeaderGap);

        float backingWidth = SidePadLeft + cardWidth + SidePadRight;
        float backingHeight = SidePadY * 2f + cardHeight;
        float backingLeft = Mathf.Max(SideRightInset, Size.X - SideRightInset - backingWidth);
        _sideBacking.Position = new(backingLeft, SideTopInset);
        _sideBacking.Size = new(backingWidth, backingHeight);
        _sideRestPosition = new(backingLeft + SidePadLeft, SideTopInset + SidePadY);
        ApplySideSlide();
    }

    private void ApplySideSlide()
    {
        if (!_sideShown || !IsInstanceValid(_sideCard)) return;
        float t = !_motion || SideSlideSeconds <= 0.001f ? 1f : Mathf.Clamp(_sideSlideElapsed / SideSlideSeconds, 0f, 1f);
        float eased = InkModalController.EaseOutCubic(t);
        _sideCard.Position = _sideRestPosition + new Vector2(SideSlidePixels * (1f - eased), 0f);
        _sideCard.Modulate = new Color(1f, 1f, 1f, eased);
    }

    private void FinishSideSlide()
    {
        _sideSlideElapsed = SideSlideSeconds;
        ApplySideSlide();
    }

    private static string SideTagLabel(SideNoticeKind kind)
    {
        bool chinese = TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
        return kind switch
        {
            SideNoticeKind.Task => chinese ? "值守任务" : "WATCH OBJECTIVE",
            SideNoticeKind.LogEntry => chinese ? "值班簿 · 新记录" : "LOGBOOK · ENTRY",
            _ => chinese ? "值守提示" : "WATCH NOTICE",
        };
    }

    private Vector2 LayoutSignal(float widthLimit)
    {
        var voiceSize = FitLabel(_voice, widthLimit - SignalGap - SignalSize.X);
        return new(voiceSize.X + SignalGap + SignalSize.X, Mathf.Max(voiceSize.Y, SignalSize.Y) + SignalLineGap);
    }

    private void CenterSignal(float width, float headerWidth)
    {
        float x = (width - headerWidth) * 0.5f;
        float center = Mathf.Max(_voice.Size.Y, SignalSize.Y) * 0.5f;
        _signal.Position = new(x, center - SignalSize.Y * 0.5f);
        _voice.Position = new(x + SignalSize.X + SignalGap, center - _voice.Size.Y * 0.5f);
    }

    private void DrawSignalMeter()
    {
        const int bars = 5;
        float gap = 3f;
        float barWidth = (SignalSize.X - gap * (bars - 1)) / bars;
        float sagDim = 1f - 0.55f * _voltageSag;
        for (int i = 0; i < bars; i++)
        {
            float frac = (i + 1) / (float)bars;
            float h = Mathf.Lerp(5f, SignalSize.Y - 2f, frac);
            bool lit = _integrity >= frac - 0.14f;
            Color color = lit ? Palette.AccentBright * sagDim : Palette.Border with { A = 0.35f };
            _signal.DrawRect(new Rect2(i * (barWidth + gap), SignalSize.Y - h, barWidth, h), color);
        }
    }

    private static Vector2 FitLabel(Label label, float widthLimit)
    {
        var font = label.GetThemeFont("font");
        int fontSize = label.GetThemeFontSize("font_size");
        var natural = font.GetMultilineStringSize(label.Text, fontSize: fontSize);
        float width = Mathf.Min(Mathf.Ceil(natural.X) + 2f, widthLimit);
        label.Size = new(width, 0f);
        label.UpdateMinimumSize();
        label.Size = new(width, Mathf.Ceil(label.GetMinimumSize().Y));
        return label.Size;
    }

    private static Label AddMessageLabel(Control parent, string name, Color color, HorizontalAlignment alignment)
    {
        var label = new Label
        {
            Name = name, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.05f, 0.08f, 0.92f));
        label.AddThemeConstantOverride("outline_size", 3);
        label.AddThemeConstantOverride("line_spacing", 0);
        parent.AddChild(label);
        return label;
    }
}
