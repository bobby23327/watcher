using Godot;
using System;
using System.Globalization;

internal enum UiLanguage { Chinese, English }

internal static class UiText
{
    private const string ChineseLocale = "zh_CN";
    private const string EnglishLocale = "en";
    private const string WindowTitleKey = "UI_STARTUP_TITLE";
    internal const UiLanguage DefaultLanguage = UiLanguage.Chinese;
    internal const string VoiceLocale = "en";
    internal static event Action LanguageChanged;
    private static string _windowTitle;

    internal static string LocaleCode(UiLanguage language) => language switch
    {
        UiLanguage.Chinese => ChineseLocale,
        UiLanguage.English => EnglishLocale,
        _ => throw new ArgumentOutOfRangeException(nameof(language)),
    };

    internal static UiLanguage ParseLocale(string locale) => locale switch
    {
        ChineseLocale => UiLanguage.Chinese,
        EnglishLocale => UiLanguage.English,
        _ => throw new ArgumentOutOfRangeException(nameof(locale), locale, "Unsupported interface language."),
    };

    internal static void ApplyLanguage(UiLanguage language)
    {
        string locale = LocaleCode(language);
        bool changed = TranslationServer.GetLocale() != locale;
        if (changed) TranslationServer.SetLocale(locale);
        SyncWindowTitle();
        if (changed) LanguageChanged?.Invoke();
    }

    private static void SyncWindowTitle()
    {
        if (DisplayServer.GetName() == "headless" || Engine.IsEmbeddedInEditor()) return;
        string title = Label(WindowTitleKey);
        if (_windowTitle == title) return;
        if (Engine.GetMainLoop() is SceneTree tree && tree.Root != null) tree.Root.Title = title;
        else DisplayServer.WindowSetTitle(title);
        _windowTitle = title;
    }

    internal static string Label(StringName key)
    {
        var value = TranslationServer.Translate(key);
        if (value == key) throw new InvalidOperationException($"Missing UI translation {key}.");
        return value.ToString();
    }

    internal static string Subtitle(StringName key) => Label(key);

    internal static string Format(StringName key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Label(key), args);
}
