using Godot;
using System;

/// <summary>
/// Builds the crisp, high-legibility deep-sea industrial UI Theme shared across all player screens.
/// Replaces the subtle etched-brass skin with unmistakable borders, focus bars, solid-track sliders,
/// and capsule switches while preserving existing SeaInk* theme type variations.
/// </summary>
public static class InkUiTheme
{
    public const string BodyCjkFontPath = "res://game/ui/skin/fonts/LXGWWenKaiGBLite-Regular.ttf";
    public const string MediumCjkFontPath = "res://game/ui/skin/fonts/LXGWWenKaiGBLite-Medium.ttf";
    public const string DisplayCjkFontPath = "res://game/ui/skin/fonts/ZhuqueFangsong-Regular.ttf";
    public const string BodyLatinFontPath = "res://game/ui/skin/fonts/Vollkorn-Regular.ttf";
    public const string DisplayLatinFontPath = "res://game/ui/skin/fonts/Vollkorn-SemiBold.ttf";
    public const string TelemetryFontPath = "res://game/ui/skin/fonts/B612Mono-Regular.ttf";
    public const string TelemetryBoldFontPath = "res://game/ui/skin/fonts/B612Mono-Bold.ttf";
    public const string IndustrialFontPath = "res://game/ui/skin/fonts/DINish-Bold.ttf";
    public const string IndustrialCondensedFontPath = "res://game/ui/skin/fonts/DINishCondensed-Bold.ttf";

    public static readonly Color EnamelWhite = new(0.95f, 0.93f, 0.88f, 1f);
    private static readonly Color SubtleShadowColor = new(0.01f, 0.03f, 0.05f, 0.56f);
    private const int ToggleWidth = 44, ToggleHeight = 24;
    private const int GrabberWidth = 16, GrabberHeight = 22;

    // Cache only raw managed RGBA bytes statically so zero GodotObject references outlive ObjectDB cleanup.
    private static byte[] _toggleOnBytes;
    private static byte[] _toggleOffBytes;
    private static byte[] _toggleOnDisabledBytes;
    private static byte[] _toggleOffDisabledBytes;
    private static byte[] _sliderGrabberBytes;
    private static byte[] _sliderGrabberHighlightBytes;
    private static byte[] _sliderGrabberDisabledBytes;

    public static FontFile BodyCjkFont => LoadFont(BodyCjkFontPath);
    public static FontFile MediumCjkFont => LoadFont(MediumCjkFontPath);
    public static FontFile DisplayCjkFont => LoadFont(DisplayCjkFontPath);
    public static FontFile BodyLatinFont => LoadFont(BodyLatinFontPath);
    public static FontFile DisplayLatinFont => LoadFont(DisplayLatinFontPath);
    public static FontFile TelemetryFont => LoadFont(TelemetryFontPath);
    public static FontFile TelemetryBoldFont => LoadFont(TelemetryBoldFontPath);
    public static FontFile IndustrialFont => LoadFont(IndustrialFontPath);
    public static FontFile IndustrialCondensedFont => LoadFont(IndustrialCondensedFontPath);
    public static FontFile SerifFont => BodyCjkFont;
    public static FontFile MonoFont => TelemetryFont;

    public static FontVariation CreateBodyFont(int glyphSpacing = 0) => new()
    {
        BaseFont = BodyLatinFont,
        Fallbacks = [BodyCjkFont],
        SpacingGlyph = glyphSpacing,
    };

    public static FontVariation CreateEmphasisFont(int glyphSpacing = 0) => new()
    {
        BaseFont = DisplayLatinFont,
        Fallbacks = [MediumCjkFont],
        SpacingGlyph = glyphSpacing,
    };

    public static FontVariation CreateDisplayFont(int glyphSpacing = 2) => new()
    {
        BaseFont = DisplayLatinFont,
        Fallbacks = [DisplayCjkFont, MediumCjkFont],
        SpacingGlyph = glyphSpacing,
    };

    public static FontVariation CreateTelemetryFont() => CreateTelemetryFont(glyphSpacing: 1, bold: false);

    public static FontVariation CreateTelemetryFont(int glyphSpacing, bool bold = false) => new()
    {
        BaseFont = bold ? TelemetryBoldFont : TelemetryFont,
        Fallbacks = [MediumCjkFont],
        SpacingGlyph = glyphSpacing,
        OpentypeFeatures = CreateTabularFeatures(),
    };

    public static FontVariation CreateWorldReadoutFont() => new()
    {
        BaseFont = TelemetryBoldFont,
        Fallbacks = [MediumCjkFont],
        OpentypeFeatures = CreateTabularFeatures(),
    };

    public static FontVariation CreateWorldPlaqueFont() => new()
    {
        BaseFont = DisplayLatinFont,
        Fallbacks = [DisplayCjkFont, MediumCjkFont],
        SpacingGlyph = 1,
    };

    private static Godot.Collections.Dictionary CreateTabularFeatures() => new()
    {
        ["tnum"] = 1,
        ["zero"] = 1,
    };

    public static Theme BaseTheme => BuildTheme(InkThemePreset.Abyssal);

    internal static Theme CreateScaledTheme(UiPreferences preferences, InkThemePreset preset = InkThemePreset.Abyssal)
    {
        var baseTheme = BuildTheme(preset);
        var theme = (Theme)baseTheme.Duplicate();
        ApplyTextScale(theme, baseTheme, preferences);
        return theme;
    }

    internal static void ApplyTextScale(Theme target, Theme source, UiPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        target.DefaultFontSize = preferences.ScaleFontSize(source.DefaultFontSize);
        foreach (string type in source.GetTypeList())
        foreach (string item in source.GetFontSizeList(type))
            target.SetFontSize(item, type, preferences.ScaleFontSize(source.GetFontSize(item, type)));
    }

    public static void ApplyButtonPalette(Button button, InkThemePreset preset, bool primary = false)
    {
        ArgumentNullException.ThrowIfNull(button);
        var p = InkThemePalette.For(preset);
        var normal = primary
            ? MakeBox(p.SurfaceHover, p.Accent, border: 2, radius: 4, padX: 16, padY: 9, leftAccent: 3, leftColor: p.AccentBright)
            : MakeBox(p.SurfaceFill, p.Border, border: 1, radius: 4, padX: 16, padY: 9);
        var hover = MakeBox(p.SurfaceHover, p.BorderFocused, border: 2, radius: 4, padX: 16, padY: 9, leftAccent: 3, leftColor: p.AccentBright);
        var focus = MakeBox(p.SurfaceHover.Lightened(0.08f), p.BorderFocused, border: 2, radius: 4, padX: 16, padY: 9, leftAccent: 4, leftColor: p.AccentBright);
        var pressed = MakeBox(p.Accent.Darkened(0.32f), p.AccentBright, border: 2, radius: 4, padX: 16, padY: 9, leftAccent: 4, leftColor: Colors.White);
        var disabled = MakeBox(p.SurfaceFill with { A = 0.42f }, p.Border with { A = 0.24f }, border: 1, radius: 4, padX: 16, padY: 9);

        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("focus", focus);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.AddThemeStyleboxOverride("disabled", disabled);
        button.AddThemeColorOverride("font_color", primary ? EnamelWhite : p.TextPrimary);
        button.AddThemeColorOverride("font_hover_color", EnamelWhite);
        button.AddThemeColorOverride("font_focus_color", EnamelWhite);
        button.AddThemeColorOverride("font_pressed_color", EnamelWhite);
        button.AddThemeColorOverride("font_disabled_color", p.TextMuted with { A = 0.56f });
    }

    public static Theme BuildTheme(InkThemePreset preset)
    {
        EnsurePixelBuffers();
        var p = InkThemePalette.For(preset);
        var theme = new Theme
        {
            DefaultFont = CreateBodyFont(),
            DefaultFontSize = 19,
        };

        StyleButtons(theme, p);
        StyleTabs(theme, p);
        StyleLabels(theme, p);
        StyleSliders(theme, p);
        StyleCheckButtons(theme, p);
        StyleSeparatorsAndScrollbars(theme, p);
        StylePopupsAndOptions(theme, p);
        StyleProgressBars(theme, p);
        StyleVariations(theme, p);
        return theme;
    }

    private static void StyleButtons(Theme theme, InkThemePalette p)
    {
        var normal = MakeBox(p.SurfaceFill, p.Border, border: 1, radius: 4, padX: 14, padY: 8);
        var hover = MakeBox(p.SurfaceHover, p.BorderFocused, border: 2, radius: 4, padX: 14, padY: 8, leftAccent: 3, leftColor: p.AccentBright);
        var focus = MakeBox(p.SurfaceHover.Lightened(0.08f), p.BorderFocused, border: 2, radius: 4, padX: 14, padY: 8, leftAccent: 4, leftColor: p.AccentBright);
        var pressed = MakeBox(p.Accent.Darkened(0.28f), p.AccentBright, border: 2, radius: 4, padX: 14, padY: 8, leftAccent: 4, leftColor: EnamelWhite);
        var disabled = MakeBox(p.SurfaceFill with { A = 0.42f }, p.Border with { A = 0.24f }, border: 1, radius: 4, padX: 14, padY: 8);

        theme.SetFont("font", "Button", CreateEmphasisFont());
        theme.SetStylebox("normal", "Button", normal);
        theme.SetStylebox("hover", "Button", hover);
        theme.SetStylebox("focus", "Button", focus);
        theme.SetStylebox("pressed", "Button", pressed);
        theme.SetStylebox("hover_pressed", "Button", pressed);
        theme.SetStylebox("disabled", "Button", disabled);

        theme.SetColor("font_color", "Button", p.TextPrimary);
        theme.SetColor("font_hover_color", "Button", EnamelWhite);
        theme.SetColor("font_focus_color", "Button", EnamelWhite);
        theme.SetColor("font_pressed_color", "Button", EnamelWhite);
        theme.SetColor("font_hover_pressed_color", "Button", EnamelWhite);
        theme.SetColor("font_disabled_color", "Button", p.TextMuted with { A = 0.54f });
        theme.SetConstant("outline_size", "Button", 0);
    }

    private static void StyleTabs(Theme theme, InkThemePalette p)
    {
        var tabNormal = MakeBox(p.SurfaceFill with { A = 0.72f }, p.Border with { A = 0.45f }, border: 1, radius: 4, padX: 12, padY: 8);
        var tabHover = MakeBox(p.SurfaceHover, p.BorderFocused, border: 1, radius: 4, padX: 12, padY: 8, bottomAccent: 2, bottomColor: p.AccentBright);
        var tabFocus = MakeBox(p.SurfaceHover.Lightened(0.08f), p.BorderFocused, border: 2, radius: 4, padX: 12, padY: 8, bottomAccent: 3, bottomColor: p.AccentBright);
        var tabSelected = MakeBox(p.Accent.Darkened(0.32f), p.AccentBright, border: 1, radius: 4, padX: 12, padY: 8, bottomAccent: 3, bottomColor: p.AccentBright);

        theme.SetTypeVariation("SeaInkTab", "Button");
        theme.SetFont("font", "SeaInkTab", CreateEmphasisFont(glyphSpacing: 1));
        theme.SetFontSize("font_size", "SeaInkTab", 18);
        theme.SetStylebox("normal", "SeaInkTab", tabNormal);
        theme.SetStylebox("hover", "SeaInkTab", tabHover);
        theme.SetStylebox("focus", "SeaInkTab", tabFocus);
        theme.SetStylebox("pressed", "SeaInkTab", tabSelected);
        theme.SetStylebox("hover_pressed", "SeaInkTab", tabSelected);
        theme.SetColor("font_color", "SeaInkTab", p.TextPrimary);
        theme.SetColor("font_pressed_color", "SeaInkTab", EnamelWhite);
        theme.SetColor("font_hover_color", "SeaInkTab", EnamelWhite);
        theme.SetColor("font_focus_color", "SeaInkTab", EnamelWhite);
    }

    private static void StyleLabels(Theme theme, InkThemePalette p)
    {
        theme.SetColor("font_color", "Label", p.TextPrimary);
        theme.SetConstant("outline_size", "Label", 0);
        theme.SetColor("font_shadow_color", "Label", SubtleShadowColor);
        theme.SetConstant("shadow_offset_x", "Label", 0);
        theme.SetConstant("shadow_offset_y", "Label", 1);
    }

    private static void StyleSliders(Theme theme, InkThemePalette p)
    {
        var track = new StyleBoxFlat
        {
            BgColor = new Color(0.035f, 0.082f, 0.115f, 0.92f),
            BorderColor = p.Border,
            ContentMarginTop = 3f,
            ContentMarginBottom = 3f,
        };
        track.SetBorderWidthAll(1);
        track.SetCornerRadiusAll(3);

        var fill = new StyleBoxFlat
        {
            BgColor = p.Accent,
            ContentMarginTop = 3f,
            ContentMarginBottom = 3f,
        };
        fill.SetCornerRadiusAll(3);

        var fillHighlight = new StyleBoxFlat
        {
            BgColor = p.AccentBright,
            ContentMarginTop = 3f,
            ContentMarginBottom = 3f,
        };
        fillHighlight.SetCornerRadiusAll(3);

        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", fill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", fillHighlight);
        theme.SetIcon("grabber", "HSlider", TextureFromBytes(GrabberWidth, GrabberHeight, _sliderGrabberBytes));
        theme.SetIcon("grabber_highlight", "HSlider", TextureFromBytes(GrabberWidth, GrabberHeight, _sliderGrabberHighlightBytes));
        theme.SetIcon("grabber_disabled", "HSlider", TextureFromBytes(GrabberWidth, GrabberHeight, _sliderGrabberDisabledBytes));
    }

    private static void StyleCheckButtons(Theme theme, InkThemePalette p)
    {
        var transparent = new StyleBoxEmpty { ContentMarginLeft = 6f, ContentMarginRight = 6f, ContentMarginTop = 4f, ContentMarginBottom = 4f };
        var hover = MakeBox(p.SurfaceFill with { A = 0.56f }, p.Border, border: 1, radius: 4, padX: 6, padY: 4);
        var focus = MakeBox(p.SurfaceHover with { A = 0.72f }, p.BorderFocused, border: 2, radius: 4, padX: 6, padY: 4, leftAccent: 3, leftColor: p.AccentBright);

        theme.SetStylebox("normal", "CheckButton", transparent);
        theme.SetStylebox("pressed", "CheckButton", transparent);
        theme.SetStylebox("hover", "CheckButton", hover);
        theme.SetStylebox("hover_pressed", "CheckButton", hover);
        theme.SetStylebox("focus", "CheckButton", focus);
        theme.SetStylebox("disabled", "CheckButton", transparent);

        var toggleOn = TextureFromBytes(ToggleWidth, ToggleHeight, _toggleOnBytes);
        var toggleOff = TextureFromBytes(ToggleWidth, ToggleHeight, _toggleOffBytes);
        var toggleOnDis = TextureFromBytes(ToggleWidth, ToggleHeight, _toggleOnDisabledBytes);
        var toggleOffDis = TextureFromBytes(ToggleWidth, ToggleHeight, _toggleOffDisabledBytes);
        theme.SetIcon("checked", "CheckButton", toggleOn);
        theme.SetIcon("checked_mirrored", "CheckButton", toggleOn);
        theme.SetIcon("unchecked", "CheckButton", toggleOff);
        theme.SetIcon("unchecked_mirrored", "CheckButton", toggleOff);
        theme.SetIcon("checked_disabled", "CheckButton", toggleOnDis);
        theme.SetIcon("checked_disabled_mirrored", "CheckButton", toggleOnDis);
        theme.SetIcon("unchecked_disabled", "CheckButton", toggleOffDis);
        theme.SetIcon("unchecked_disabled_mirrored", "CheckButton", toggleOffDis);

        theme.SetColor("font_color", "CheckButton", p.TextPrimary);
        theme.SetColor("font_pressed_color", "CheckButton", EnamelWhite);
        theme.SetColor("font_hover_color", "CheckButton", EnamelWhite);
        theme.SetColor("font_hover_pressed_color", "CheckButton", EnamelWhite);
        theme.SetColor("font_focus_color", "CheckButton", EnamelWhite);
        theme.SetConstant("h_separation", "CheckButton", 10);
    }

    private static void StyleSeparatorsAndScrollbars(Theme theme, InkThemePalette p)
    {
        var sep = new StyleBoxFlat
        {
            BgColor = p.Border with { A = 0.42f },
            ContentMarginTop = 1f,
            ContentMarginBottom = 1f,
        };
        theme.SetStylebox("separator", "HSeparator", sep);

        var scrollTrack = new StyleBoxFlat
        {
            BgColor = new Color(0.03f, 0.07f, 0.10f, 0.55f),
            ContentMarginLeft = 4f,
            ContentMarginRight = 4f,
        };
        scrollTrack.SetCornerRadiusAll(4);

        var grabber = new StyleBoxFlat { BgColor = p.Border with { A = 0.72f } };
        grabber.SetCornerRadiusAll(4);
        var grabberHover = new StyleBoxFlat { BgColor = p.AccentBright };
        grabberHover.SetCornerRadiusAll(4);

        theme.SetStylebox("scroll", "VScrollBar", scrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", grabber);
        theme.SetStylebox("grabber_highlight", "VScrollBar", grabberHover);
        theme.SetStylebox("grabber_pressed", "VScrollBar", grabberHover);
    }

    private static void StylePopupsAndOptions(Theme theme, InkThemePalette p)
    {
        var popupPanel = MakeBox(new Color(0.035f, 0.082f, 0.115f, 0.97f), p.BorderFocused, border: 2, radius: 4, padX: 6, padY: 6);
        var popupHover = MakeBox(p.SurfaceHover, p.AccentBright, border: 1, radius: 3, padX: 10, padY: 6);
        theme.SetStylebox("panel", "PopupMenu", popupPanel);
        theme.SetStylebox("hover", "PopupMenu", popupHover);
        theme.SetColor("font_color", "PopupMenu", p.TextPrimary);
        theme.SetColor("font_hover_color", "PopupMenu", EnamelWhite);

        var optionNormal = MakeBox(p.SurfaceFill, p.Border, border: 1, radius: 4, padX: 12, padY: 8);
        var optionHover = MakeBox(p.SurfaceHover, p.BorderFocused, border: 2, radius: 4, padX: 12, padY: 8);
        theme.SetFont("font", "OptionButton", CreateEmphasisFont());
        theme.SetStylebox("normal", "OptionButton", optionNormal);
        theme.SetStylebox("hover", "OptionButton", optionHover);
        theme.SetStylebox("pressed", "OptionButton", optionHover);
        theme.SetStylebox("focus", "OptionButton", optionHover);
        theme.SetColor("font_color", "OptionButton", p.TextPrimary);
        theme.SetColor("font_hover_color", "OptionButton", EnamelWhite);
        theme.SetColor("font_focus_color", "OptionButton", EnamelWhite);
    }

    private static void StyleProgressBars(Theme theme, InkThemePalette p)
    {
        var bg = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.09f, 0.13f, 0.88f),
            BorderColor = p.Border with { A = 0.45f },
        };
        bg.SetBorderWidthAll(1);
        bg.SetCornerRadiusAll(2);
        var fill = new StyleBoxFlat { BgColor = p.AccentBright };
        fill.SetCornerRadiusAll(2);
        theme.SetStylebox("background", "ProgressBar", bg);
        theme.SetStylebox("fill", "ProgressBar", fill);
    }

    private static void StyleVariations(Theme theme, InkThemePalette p)
    {
        var displayTitleFont = CreateDisplayFont(glyphSpacing: 3);
        var displayEntryFont = CreateDisplayFont(glyphSpacing: 1);
        var headingFont = CreateEmphasisFont(glyphSpacing: 1);
        var bodyFont = CreateBodyFont();
        var telemetryFont = CreateTelemetryFont(glyphSpacing: 1);
        var settingValueFont = CreateTelemetryFont(glyphSpacing: 0);

        theme.SetTypeVariation("SeaInkTitle", "Label");
        theme.SetFont("font", "SeaInkTitle", displayTitleFont);
        theme.SetFontSize("font_size", "SeaInkTitle", 40);
        theme.SetColor("font_color", "SeaInkTitle", EnamelWhite);

        theme.SetTypeVariation("SeaInkHeading", "Label");
        theme.SetFont("font", "SeaInkHeading", headingFont);
        theme.SetFontSize("font_size", "SeaInkHeading", 24);
        theme.SetColor("font_color", "SeaInkHeading", p.AccentBright.Lerp(EnamelWhite, 0.50f));

        theme.SetTypeVariation("SeaInkTelemetry", "Label");
        theme.SetFontSize("font_size", "SeaInkTelemetry", 14);
        theme.SetFont("font", "SeaInkTelemetry", telemetryFont);
        theme.SetColor("font_color", "SeaInkTelemetry", p.TextMuted.Lerp(p.TextPrimary, 0.35f));
        theme.SetColor("font_outline_color", "SeaInkTelemetry", new Color(0.02f, 0.05f, 0.08f, 0.85f));
        theme.SetConstant("outline_size", "SeaInkTelemetry", 1);

        theme.SetTypeVariation("SeaInkSettingValue", "Label");
        theme.SetFontSize("font_size", "SeaInkSettingValue", 17);
        theme.SetFont("font", "SeaInkSettingValue", settingValueFont);
        theme.SetColor("font_color", "SeaInkSettingValue", p.TextPrimary);

        theme.SetTypeVariation("SeaInkOption", "Button");
        theme.SetFontSize("font_size", "SeaInkOption", 18);

        theme.SetTypeVariation("SeaInkLogbookTitle", "Label");
        theme.SetFont("font", "SeaInkLogbookTitle", displayTitleFont);
        theme.SetFontSize("font_size", "SeaInkLogbookTitle", 34);
        theme.SetColor("font_color", "SeaInkLogbookTitle", EnamelWhite);

        theme.SetTypeVariation("SeaInkLogbookEntry", "Label");
        theme.SetFont("font", "SeaInkLogbookEntry", displayEntryFont);
        theme.SetFontSize("font_size", "SeaInkLogbookEntry", 28);
        theme.SetColor("font_color", "SeaInkLogbookEntry", EnamelWhite);

        theme.SetTypeVariation("SeaInkLogbookBody", "Label");
        theme.SetFont("font", "SeaInkLogbookBody", bodyFont);
        theme.SetFontSize("font_size", "SeaInkLogbookBody", 22);
        theme.SetColor("font_color", "SeaInkLogbookBody", p.TextPrimary);

        theme.SetTypeVariation("SeaInkLogbookMetadata", "Label");
        theme.SetFont("font", "SeaInkLogbookMetadata", headingFont);
        theme.SetFontSize("font_size", "SeaInkLogbookMetadata", 17);
        theme.SetColor("font_color", "SeaInkLogbookMetadata", p.AccentBright);

        theme.SetTypeVariation("SeaInkLogbookTime", "Label");
        theme.SetFontSize("font_size", "SeaInkLogbookTime", 17);
        theme.SetFont("font", "SeaInkLogbookTime", settingValueFont);
        theme.SetColor("font_color", "SeaInkLogbookTime", p.TextMuted);
    }

    private static StyleBoxFlat MakeBox(
        Color fill,
        Color borderColor,
        int border,
        int radius,
        float padX,
        float padY,
        int leftAccent = 0,
        Color? leftColor = null,
        int bottomAccent = 0,
        Color? bottomColor = null)
    {
        var box = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = leftColor ?? bottomColor ?? borderColor,
            ContentMarginLeft = padX,
            ContentMarginRight = padX,
            ContentMarginTop = padY,
            ContentMarginBottom = padY,
            AntiAliasing = true,
        };
        box.SetBorderWidthAll(border);
        if (leftAccent > 0) box.BorderWidthLeft = leftAccent;
        if (bottomAccent > 0) box.BorderWidthBottom = bottomAccent;
        box.SetCornerRadiusAll(radius);
        return box;
    }

    private static void EnsurePixelBuffers()
    {
        if (_toggleOnBytes != null) return;
        _toggleOnBytes = BuildToggleBytes(checkedState: true, disabled: false);
        _toggleOffBytes = BuildToggleBytes(checkedState: false, disabled: false);
        _toggleOnDisabledBytes = BuildToggleBytes(checkedState: true, disabled: true);
        _toggleOffDisabledBytes = BuildToggleBytes(checkedState: false, disabled: true);
        _sliderGrabberBytes = BuildSliderGrabberBytes(highlight: false, disabled: false);
        _sliderGrabberHighlightBytes = BuildSliderGrabberBytes(highlight: true, disabled: false);
        _sliderGrabberDisabledBytes = BuildSliderGrabberBytes(highlight: false, disabled: true);
    }

    private static ImageTexture TextureFromBytes(int width, int height, byte[] rgba)
    {
        using var img = Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba);
        return ImageTexture.CreateFromImage(img);
    }

    private static void WritePixel(byte[] rgba, int width, int x, int y, Color c)
    {
        int i = (y * width + x) * 4;
        rgba[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(c.R * 255f), 0, 255);
        rgba[i + 1] = (byte)Mathf.Clamp(Mathf.RoundToInt(c.G * 255f), 0, 255);
        rgba[i + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt(c.B * 255f), 0, 255);
        rgba[i + 3] = (byte)Mathf.Clamp(Mathf.RoundToInt(c.A * 255f), 0, 255);
    }

    private static byte[] BuildToggleBytes(bool checkedState, bool disabled)
    {
        const int w = ToggleWidth, h = ToggleHeight;
        var rgba = new byte[w * h * 4];
        float cy = (h - 1) * 0.5f;
        float radius = h * 0.5f - 1.5f;
        float leftX = radius + 1.5f;
        float rightX = w - radius - 1.5f;
        float knobX = checkedState ? rightX : leftX;
        float knobRadius = radius - 3.2f;

        Color fill = checkedState
            ? new Color(0.16f, 0.52f, 0.66f, disabled ? 0.45f : 0.96f)
            : new Color(0.06f, 0.13f, 0.18f, disabled ? 0.45f : 0.92f);
        Color rim = checkedState
            ? new Color(0.52f, 0.89f, 0.98f, disabled ? 0.42f : 1f)
            : new Color(0.38f, 0.58f, 0.68f, disabled ? 0.36f : 0.88f);
        Color knob = checkedState
            ? new Color(0.96f, 0.99f, 1.00f, disabled ? 0.55f : 1f)
            : new Color(0.72f, 0.83f, 0.88f, disabled ? 0.48f : 0.95f);

        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float px = x + 0.5f, py = y + 0.5f;
            float clampedX = Mathf.Clamp(px, leftX, rightX);
            float pillDist = new Vector2(px - clampedX, py - cy).Length() - radius;
            float pillAlpha = 1f - Mathf.SmoothStep(-0.9f, 0.9f, pillDist);
            if (pillAlpha <= 0.001f) continue;
            float rimMask = Mathf.SmoothStep(-2.1f, -0.6f, pillDist);
            Color c = fill.Lerp(rim, rimMask);
            c.A *= pillAlpha;

            float knobDist = new Vector2(px - knobX, py - cy).Length() - knobRadius;
            float knobAlpha = 1f - Mathf.SmoothStep(-0.85f, 0.85f, knobDist);
            if (knobAlpha > 0.001f) c = c.Lerp(knob, knobAlpha);
            WritePixel(rgba, w, x, y, c);
        }
        return rgba;
    }

    private static byte[] BuildSliderGrabberBytes(bool highlight, bool disabled)
    {
        const int w = GrabberWidth, h = GrabberHeight;
        var rgba = new byte[w * h * 4];
        float cx = w * 0.5f, cy = h * 0.5f;
        Color body = highlight
            ? new Color(0.92f, 0.98f, 1.00f, 1f)
            : disabled ? new Color(0.50f, 0.62f, 0.68f, 0.62f) : new Color(0.78f, 0.93f, 0.98f, 1f);
        Color outline = new(0.02f, 0.07f, 0.11f, disabled ? 0.55f : 0.96f);

        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Vector2 q = new Vector2(MathF.Abs(x + 0.5f - cx), MathF.Abs(y + 0.5f - cy)) - new Vector2(3.2f, 5.8f);
            float dist = new Vector2(MathF.Max(q.X, 0f), MathF.Max(q.Y, 0f)).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0f) - 2.6f;
            float outerAlpha = 1f - Mathf.SmoothStep(-0.8f, 0.8f, dist - 1.4f);
            if (outerAlpha <= 0.001f) continue;
            float innerAlpha = 1f - Mathf.SmoothStep(-0.75f, 0.75f, dist);
            Color c = outline.Lerp(body, innerAlpha);
            c.A *= outerAlpha;
            WritePixel(rgba, w, x, y, c);
        }
        return rgba;
    }

    private static FontFile LoadFont(string path) => GD.Load<FontFile>(path)
        ?? throw new InvalidOperationException($"Missing UI font '{path}'.");
}
