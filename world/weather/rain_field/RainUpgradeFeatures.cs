using Godot;
using System;

[Flags]
internal enum RainUpgradeFeatures
{
    Off = 0,
    SolarStreaks = 1 << 0,
    SharedField = 1 << 1,
    PorchWetness = 1 << 2,
    All = SolarStreaks | SharedField | PorchWetness
}

internal static class RainUpgradeSelection
{
    private const string Option = "rain-upgrade=";
    internal static RainUpgradeFeatures Requested { get; } = ParseArguments(OS.GetCmdlineUserArgs());

    internal static RainUpgradeFeatures ParseArguments(string[] arguments)
    {
        RainUpgradeFeatures? selection = null;
        foreach (string argument in arguments)
        {
            if (!argument.StartsWith(Option, StringComparison.Ordinal)) continue;
            if (selection.HasValue) throw new ArgumentException("Specify rain-upgrade once.", nameof(arguments));
            selection = ParseSelection(argument[Option.Length..]);
        }
        return selection ?? RainUpgradeFeatures.Off;
    }

    private static RainUpgradeFeatures ParseSelection(string selection)
    {
        if (selection == "all") return RainUpgradeFeatures.All;
        if (selection == "off") return RainUpgradeFeatures.Off;
        var features = RainUpgradeFeatures.Off;
        foreach (string value in selection.Split(','))
        {
            features |= value switch
            {
                "sun" => RainUpgradeFeatures.SolarStreaks,
                "field" => RainUpgradeFeatures.SharedField,
                "porch" => RainUpgradeFeatures.PorchWetness,
                _ => throw new ArgumentException($"Unknown rain-upgrade '{value}'. Use off, sun, field, porch or all.")
            };
        }
        return features;
    }
}
