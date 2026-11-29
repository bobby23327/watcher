using Godot;
using System;
using System.Globalization;

internal static class UiText
{
    private const string Resource = "res://game/ui/ui_text.zh_CN.translation";
    internal const string VoiceLocale = "en";
    private static readonly Lazy<Translation> Chinese = new(() => SeaInkAssets.Load<Translation>(Resource));

    internal static string Label(StringName key)
    {
        var value = TranslationServer.Translate(key);
        return value != key ? value.ToString() : Subtitle(key);
    }

    internal static string Subtitle(StringName key)
    {
        string text = Chinese.Value.GetMessage(key).ToString();
        return text.Length != 0 ? text : throw new InvalidOperationException($"Missing UI translation {key}.");
    }

    internal static string Format(StringName key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Label(key), args);
}
