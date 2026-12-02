using Godot;
using System;
using System.IO;

internal readonly record struct CameraComfort(float VerticalFov, bool ReducedMotion)
{
    internal const float DefaultVerticalFov = 74f;
    internal const float MinVerticalFov = 60f;
    internal const float MaxVerticalFov = 90f;
    internal const float VerticalFovStep = 1f;
    internal static CameraComfort Defaults { get; } = new(DefaultVerticalFov, false);

    internal void Validate()
    {
        if (!float.IsFinite(VerticalFov) || VerticalFov is < MinVerticalFov or > MaxVerticalFov)
            throw new ArgumentOutOfRangeException(nameof(VerticalFov), VerticalFov, "Vertical field of view is outside the patrol range.");
    }
}

internal readonly record struct CaptionPreferences(float TextScale, float BackgroundOpacity,
    bool ShowSpeaker, bool ShowDirection, bool EssentialOnly)
{
    internal const float DefaultBackgroundOpacity = 0.65f;
    internal const float BackgroundOpacityStep = 0.05f;
    internal static CaptionPreferences Defaults { get; } = new(1f, DefaultBackgroundOpacity, true, true, false);

    internal int ScaleFontSize(int size) => Mathf.RoundToInt(size * TextScale);
    internal Color BackgroundColor => new(0.025f, 0.035f, 0.044f, BackgroundOpacity);
}

internal readonly record struct UiPreferences(bool Motion, bool StableSubtitles, float InkOpacity, bool ShowButtonHints)
{
    internal static UiPreferences Defaults { get; } = new(true, true, 1f, true);
    internal const double MinInkOpacity = 0.75, MaxInkOpacity = 1.5, InkOpacityStep = 0.05;
    internal const float DefaultTextScale = 1f, MaxTextScale = 1.5f, TextScaleStep = 0.05f;
    internal UiLanguage Language { get; init; } = UiText.DefaultLanguage;
    internal float TextScale { get; init; } = DefaultTextScale;
    internal float VerticalFov { get; init; } = CameraComfort.DefaultVerticalFov;
    internal bool ReducedMotion { get; init; }
    internal bool CenterPoint { get; init; }
    internal bool ReduceFlashes { get; init; }
    internal CaptionPreferences Captions { get; init; } = CaptionPreferences.Defaults;
    internal CameraComfort Camera => new(VerticalFov, ReducedMotion);
    internal bool AnimateInterface => Motion && !ReducedMotion;
    internal int ScaleFontSize(int size) => Mathf.RoundToInt(size * TextScale);

    private const string Section = "ui";
    private const string LocaleKey = "locale";
    private const string TextScaleKey = "text_scale";
    private const string MotionKey = "motion";
    private const string StableSubtitlesKey = "stable_subtitles";
    private const string InkOpacityKey = "ink_opacity";
    private const string ShowButtonHintsKey = "show_button_hints";
    private const string VerticalFovKey = "vertical_fov";
    private const string ReducedMotionKey = "reduced_motion";
    private const string CenterPointKey = "center_point";
    private const string ReduceFlashesKey = "reduce_flashes";
    private const string CaptionSizeKey = "caption_size";
    private const string CaptionBackgroundKey = "caption_background";
    private const string CaptionSpeakersKey = "caption_speakers";
    private const string CaptionDirectionsKey = "caption_directions";
    private const string EssentialCaptionsKey = "essential_captions_only";

    internal static UiPreferences Read(ConfigFile state) => new(
        ReadValue(state, MotionKey, Defaults.Motion).AsBool(),
        ReadValue(state, StableSubtitlesKey, Defaults.StableSubtitles).AsBool(),
        ReadNumber(state, InkOpacityKey, Defaults.InkOpacity, MinInkOpacity, MaxInkOpacity),
        ReadValue(state, ShowButtonHintsKey, Defaults.ShowButtonHints).AsBool())
    {
        Language = ReadLanguage(state),
        TextScale = ReadNumber(state, TextScaleKey, DefaultTextScale, DefaultTextScale, MaxTextScale),
        VerticalFov = ReadNumber(state, VerticalFovKey, CameraComfort.DefaultVerticalFov,
            CameraComfort.MinVerticalFov, CameraComfort.MaxVerticalFov),
        ReducedMotion = ReadValue(state, ReducedMotionKey, Defaults.ReducedMotion).AsBool(),
        CenterPoint = ReadValue(state, CenterPointKey, Defaults.CenterPoint).AsBool(),
        ReduceFlashes = ReadValue(state, ReduceFlashesKey, Defaults.ReduceFlashes).AsBool(),
        Captions = ReadCaptions(state),
    };

    private static UiLanguage ReadLanguage(ConfigFile state)
    {
        string code = ReadValue(state, LocaleKey, UiText.LocaleCode(Defaults.Language)).AsString();
        try { return UiText.ParseLocale(code); }
        catch (ArgumentOutOfRangeException error)
        {
            throw new InvalidDataException($"Unsupported language at {Section}/{LocaleKey}: {code}.", error);
        }
    }

    private static CaptionPreferences ReadCaptions(ConfigFile state) => new(
        ReadNumber(state, CaptionSizeKey, Defaults.Captions.TextScale, DefaultTextScale, MaxTextScale),
        ReadNumber(state, CaptionBackgroundKey, Defaults.Captions.BackgroundOpacity, 0, 1),
        ReadValue(state, CaptionSpeakersKey, Defaults.Captions.ShowSpeaker).AsBool(),
        ReadValue(state, CaptionDirectionsKey, Defaults.Captions.ShowDirection).AsBool(),
        ReadValue(state, EssentialCaptionsKey, Defaults.Captions.EssentialOnly).AsBool());

    internal void Write(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.SetValue(Section, LocaleKey, UiText.LocaleCode(Language));
        state.SetValue(Section, TextScaleKey, TextScale);
        state.SetValue(Section, MotionKey, Motion);
        state.SetValue(Section, StableSubtitlesKey, StableSubtitles);
        state.SetValue(Section, InkOpacityKey, InkOpacity);
        state.SetValue(Section, ShowButtonHintsKey, ShowButtonHints);
        state.SetValue(Section, VerticalFovKey, VerticalFov);
        state.SetValue(Section, ReducedMotionKey, ReducedMotion);
        state.SetValue(Section, CenterPointKey, CenterPoint);
        state.SetValue(Section, ReduceFlashesKey, ReduceFlashes);
        state.SetValue(Section, CaptionSizeKey, Captions.TextScale);
        state.SetValue(Section, CaptionBackgroundKey, Captions.BackgroundOpacity);
        state.SetValue(Section, CaptionSpeakersKey, Captions.ShowSpeaker);
        state.SetValue(Section, CaptionDirectionsKey, Captions.ShowDirection);
        state.SetValue(Section, EssentialCaptionsKey, Captions.EssentialOnly);
    }

    private static float ReadNumber(ConfigFile state, string key, float fallback, double minimum, double maximum)
    {
        double value = ReadValue(state, key, fallback).AsDouble();
        if (!double.IsFinite(value) || value < minimum || value > maximum)
            throw new InvalidDataException($"Value at {Section}/{key} is outside [{minimum}, {maximum}]: {value}.");
        return (float)value;
    }

    private static Variant ReadValue(ConfigFile state, string key, Variant fallback)
    {
        ArgumentNullException.ThrowIfNull(state);
        Variant value = state.GetValue(Section, key, fallback);
        if (value.VariantType != fallback.VariantType)
            throw new InvalidDataException($"Expected {fallback.VariantType} at {Section}/{key}, found {value.VariantType}.");
        return value;
    }
}
