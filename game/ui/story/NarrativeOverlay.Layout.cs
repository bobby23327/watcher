using Godot;
using System;

internal partial class NarrativeOverlay
{
    private const int CaptionFontSize = 24;
    private const int SpeakerFontSize = 17;
    private const int SideTagFontSize = 13;
    private const int SideBodyFontSize = 19;
    private const float BottomInset = 105f;
    private const float MinimumTopInset = 16f;
    private const float HorizontalMargin = 68f;
    private const float MinimumTextWidth = 120f;
    private const float MaximumTextWidth = 760f;
    private const float SpeakerLineGap = 6f;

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

    private static readonly Color CaptionOutlineColor = new(0.01f, 0.03f, 0.05f, 0.96f);
    private static readonly Color CaptionShadowColor = new(0.0f, 0.01f, 0.025f, 0.72f);
    private static readonly Color SideOutlineColor = new(0.02f, 0.05f, 0.08f, 0.92f);
    private static readonly InkThemePalette Palette = InkThemePalette.Abyssal;
    private static readonly InkThemePalette FrostPalette = InkThemePalette.Frost;

    private Control _message;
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
        // Bottom pure-text speech subtitle channel (preserves Message/Speaker & Message/Text paths).
        _message = new Control { Name = "Message", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_message);

        _voice = AddCaptionLabel(_message, "Speaker", Palette.AccentBright, SpeakerFontSize);
        _voice.ThemeTypeVariation = "SeaInkTelemetry";
        _body = AddCaptionLabel(_message, "Text", Palette.TextPrimary, CaptionFontSize);

        // Upper-right side notice channel for tasks, hints, and logbook discoveries.
        _sideInk = new InkModalController { Name = "SideNoticeInk" };
        AddChild(_sideInk);

        _sideBacking = new Control { Name = "SideNoticeBacking", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_sideBacking);

        _sideCard = new Control { Name = "SideNotice", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_sideCard);

        _sideAccent = new ColorRect { Name = "AccentBar", MouseFilter = MouseFilterEnum.Ignore, Color = Palette.AccentBright };
        _sideCard.AddChild(_sideAccent);

        _sideHeader = AddSideLabel(_sideCard, "Header", Palette.AccentBright);
        _sideHeader.ThemeTypeVariation = "SeaInkTelemetry";
        _sideHeader.AddThemeFontSizeOverride("font_size", SideTagFontSize);

        _sideBody = AddSideLabel(_sideCard, "Body", Palette.TextPrimary);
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
        _voice.Visible = _captionAppearance.ShowSpeaker;
        if (_voice.Visible)
        {
            _voice.Text = _speaker ?? string.Empty;
            _voice.AddThemeFontSizeOverride("font_size", _captionAppearance.ScaleFontSize(SpeakerFontSize));
        }
        LayoutCaption();
    }

    private void LayoutCaption()
    {
        if (!_captionShown) return;
        float widthLimit = Mathf.Clamp(Size.X - 2f * HorizontalMargin, MinimumTextWidth, MaximumTextWidth);
        Vector2 bodySize = FitLabel(_body, widthLimit);
        Vector2 voiceSize = _voice.Visible ? FitLabel(_voice, widthLimit) : Vector2.Zero;
        float headerHeight = _voice.Visible ? voiceSize.Y + SpeakerLineGap : 0f;
        float width = Mathf.Max(bodySize.X, voiceSize.X);
        float height = headerHeight + bodySize.Y;

        _message.Size = new(width, height);
        _message.Position = new((Size.X - width) * 0.5f, Mathf.Max(MinimumTopInset, Size.Y - BottomInset - height));
        if (_voice.Visible) _voice.Position = new((width - voiceSize.X) * 0.5f, 0f);
        _bodyOrigin = new((width - bodySize.X) * 0.5f, headerHeight);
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

    private static Vector2 FitLabel(Label label, float widthLimit)
    {
        var font = label.GetThemeFont("font");
        int fontSize = label.GetThemeFontSize("font_size");
        var natural = font.GetMultilineStringSize(label.Text, fontSize: fontSize);
        float width = Mathf.Min(Mathf.Ceil(natural.X) + 4f, widthLimit);
        label.Size = new(width, 0f);
        label.UpdateMinimumSize();
        label.Size = new(width, Mathf.Ceil(label.GetMinimumSize().Y));
        return label.Size;
    }

    private static Label AddCaptionLabel(Control parent, string name, Color color, int fontSize)
    {
        var label = new Label
        {
            Name = name, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", CaptionOutlineColor);
        label.AddThemeConstantOverride("outline_size", 2);
        label.AddThemeColorOverride("font_shadow_color", CaptionShadowColor);
        label.AddThemeConstantOverride("shadow_offset_x", 0);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        label.AddThemeConstantOverride("shadow_outline_size", 3);
        label.AddThemeConstantOverride("line_spacing", 4);
        parent.AddChild(label);
        return label;
    }

    private static Label AddSideLabel(Control parent, string name, Color color)
    {
        var label = new Label
        {
            Name = name, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", SideOutlineColor);
        label.AddThemeConstantOverride("outline_size", 1);
        label.AddThemeConstantOverride("line_spacing", 0);
        parent.AddChild(label);
        return label;
    }
}
