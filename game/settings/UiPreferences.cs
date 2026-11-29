using Godot;
using System.IO;

internal readonly record struct UiPreferences(bool Motion, bool StableSubtitles, float InkOpacity, bool ShowButtonHints)
{
    internal static UiPreferences Defaults { get; } = new(true, true, 1f, true);
    internal const double MinInkOpacity = 0.75, MaxInkOpacity = 1.5, InkOpacityStep = 0.05;
    private const string Section = "ui";
    private const string MotionKey = "motion";
    private const string StableSubtitlesKey = "stable_subtitles";
    private const string InkOpacityKey = "ink_opacity";
    private const string ShowButtonHintsKey = "show_button_hints";

    internal static UiPreferences Read(ConfigFile state) => new(
        ReadValue(state, MotionKey, Defaults.Motion).AsBool(),
        ReadValue(state, StableSubtitlesKey, Defaults.StableSubtitles).AsBool(),
        ReadInkOpacity(state),
        ReadValue(state, ShowButtonHintsKey, Defaults.ShowButtonHints).AsBool());

    internal void Write(ConfigFile state)
    {
        state.SetValue(Section, MotionKey, Motion);
        state.SetValue(Section, StableSubtitlesKey, StableSubtitles);
        state.SetValue(Section, InkOpacityKey, InkOpacity);
        state.SetValue(Section, ShowButtonHintsKey, ShowButtonHints);
    }

    private static float ReadInkOpacity(ConfigFile state)
    {
        double opacity = ReadValue(state, InkOpacityKey, Defaults.InkOpacity).AsDouble();
        if (!double.IsFinite(opacity) || opacity is < MinInkOpacity or > MaxInkOpacity)
            throw new InvalidDataException($"Ink opacity at {Section}/{InkOpacityKey} is outside [{MinInkOpacity}, {MaxInkOpacity}]: {opacity}.");
        return (float)opacity;
    }

    private static Variant ReadValue(ConfigFile state, string key, Variant fallback)
    {
        Variant value = state.GetValue(Section, key, fallback);
        if (value.VariantType != fallback.VariantType)
            throw new InvalidDataException($"Expected {fallback.VariantType} at {Section}/{key}, found {value.VariantType}.");
        return value;
    }
}
