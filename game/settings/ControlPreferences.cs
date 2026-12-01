using Godot;
using System;
using System.IO;

internal readonly record struct ControlPreferences(ChestHookControlMode HookMode)
{
    internal static ControlPreferences Defaults { get; } = new(ChestHookControlMode.HoldToSelect);
    private const string Section = "controls";
    private const string HookModeKey = "chest_hook_mode";

    internal static ControlPreferences Read(ConfigFile state)
    {
        Variant stored = state.GetValue(Section, HookModeKey, (int)Defaults.HookMode);
        if (stored.VariantType != Variant.Type.Int)
            throw new InvalidDataException($"Expected Int at {Section}/{HookModeKey}, found {stored.VariantType}.");
        long mode = stored.AsInt64();
        if (mode is < int.MinValue or > int.MaxValue || !Enum.IsDefined((ChestHookControlMode)(int)mode))
            throw new InvalidDataException($"Unknown chest hook mode at {Section}/{HookModeKey}: {mode}.");
        return new((ChestHookControlMode)(int)mode);
    }

    internal void Write(ConfigFile state) => state.SetValue(Section, HookModeKey, (int)HookMode);
}
