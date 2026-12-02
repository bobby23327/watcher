using Godot;
using System;
using System.IO;

internal static class SettingsValues
{
    internal static void Copy(ConfigFile source, ConfigFile destination)
    {
        foreach (var section in source.GetSections()) CopySection(source, destination, section);
    }

    internal static void CopySection(ConfigFile source, ConfigFile destination, string section)
    {
        if (!source.HasSection(section)) return;
        foreach (var key in source.GetSectionKeys(section))
            destination.SetValue(section, key, source.GetValue(section, key));
    }

    internal static bool Matches(ConfigFile candidate, ConfigFile applied, string section)
    {
        if (!candidate.HasSection(section)) return true;
        foreach (var key in candidate.GetSectionKeys(section))
            if (!MatchesKey(candidate, applied, section, key)) return false;
        return true;
    }

    internal static bool MatchesKey(ConfigFile left, ConfigFile right, string section, string key)
    {
        bool firstPresent = left.HasSectionKey(section, key);
        bool secondPresent = right.HasSectionKey(section, key);
        if (!firstPresent || !secondPresent) return firstPresent == secondPresent;
        using var first = left.GetValue(section, key);
        using var second = right.GetValue(section, key);
        if (first.VariantType != second.VariantType) return false;
        return first.VariantType switch
        {
            Variant.Type.Bool => first.AsBool() == second.AsBool(),
            Variant.Type.Int => first.AsInt64() == second.AsInt64(),
            Variant.Type.Float => first.AsDouble().Equals(second.AsDouble()),
            Variant.Type.String => string.Equals(first.AsString(), second.AsString(), StringComparison.Ordinal),
            Variant.Type.Vector2I => first.AsVector2I() == second.AsVector2I(),
            _ => throw new InvalidDataException($"Unsupported setting type at {section}/{key}: {first.VariantType}."),
        };
    }
}

internal readonly record struct SettingField<T>(
    string Section, string Id, Func<T, Variant> Encode, Func<Variant, T> Decode, Func<T, bool> IsValid)
{
    internal T Read(ConfigFile file, T fallback)
    {
        var expected = Encode(fallback);
        var value = file.GetValue(Section, Id, expected);
        if (value.VariantType != expected.VariantType)
            throw new InvalidDataException($"Expected {expected.VariantType} at {Section}/{Id}, found {value.VariantType}.");
        T decoded = Decode(value);
        if (!IsValid(decoded))
            throw new InvalidDataException($"Invalid settings value at {Section}/{Id}: {value}.");
        return decoded;
    }

    internal void Write(ConfigFile file, T value) => file.SetValue(Section, Id, Encode(value));
}
