using Godot;
using System;
using System.IO;

internal readonly record struct ControlPreferences(ChestHookControlMode HookMode)
{
    internal const string Section = "controls";
    internal const float MinSensitivity = .25f, MaxSensitivity = 3f, SensitivityStep = .05f;
    internal const float MaxDeadzone = .6f, DeadzoneStep = .01f;
    internal const float DefaultLookDeadzone = .15f, DefaultMovementDeadzone = .20f;
    internal static ControlPreferences Defaults { get; } = new(ChestHookControlMode.HoldToSelect);

    private const string HookModeKey = "chest_hook_mode";
    private const string MouseSensitivityKey = "mouse_sensitivity";
    private const string PadSensitivityKey = "pad_sensitivity";
    private const string InvertMouseKey = "invert_mouse_y";
    private const string InvertPadKey = "invert_pad_y";
    private const string PadLookDeadzoneKey = "pad_look_deadzone";
    private const string PadMovementDeadzoneKey = "pad_movement_deadzone";

    internal float MouseSensitivity { get; init; } = 1f;
    internal float PadSensitivity { get; init; } = 1f;
    internal bool InvertMouseY { get; init; }
    internal bool InvertPadY { get; init; }
    internal float PadLookDeadzone { get; init; } = DefaultLookDeadzone;
    internal float PadMovementDeadzone { get; init; } = DefaultMovementDeadzone;

    internal static ControlPreferences Read(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(ReadHookMode(state))
        {
            MouseSensitivity = ReadNumber(state, MouseSensitivityKey, Defaults.MouseSensitivity, MinSensitivity, MaxSensitivity),
            PadSensitivity = ReadNumber(state, PadSensitivityKey, Defaults.PadSensitivity, MinSensitivity, MaxSensitivity),
            InvertMouseY = ReadBoolean(state, InvertMouseKey),
            InvertPadY = ReadBoolean(state, InvertPadKey),
            PadLookDeadzone = ReadNumber(state, PadLookDeadzoneKey, DefaultLookDeadzone, 0f, MaxDeadzone),
            PadMovementDeadzone = ReadNumber(state, PadMovementDeadzoneKey, DefaultMovementDeadzone, 0f, MaxDeadzone),
        };
    }

    private static ChestHookControlMode ReadHookMode(ConfigFile state)
    {
        long mode = Require(state, HookModeKey, Variant.Type.Int, (int)Defaults.HookMode).AsInt64();
        if (mode is < int.MinValue or > int.MaxValue || !Enum.IsDefined((ChestHookControlMode)(int)mode))
            throw new InvalidDataException($"Unknown chest hook mode at {Section}/{HookModeKey}: {mode}.");
        return (ChestHookControlMode)(int)mode;
    }

    private static float ReadNumber(ConfigFile state, string key, float fallback, float min, float max)
    {
        double value = Require(state, key, Variant.Type.Float, fallback).AsDouble();
        if (!double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException($"Expected [{min}, {max}] at {Section}/{key}, found {value}.");
        return (float)value;
    }

    private static bool ReadBoolean(ConfigFile state, string key) =>
        Require(state, key, Variant.Type.Bool, false).AsBool();

    private static Variant Require(ConfigFile state, string key, Variant.Type type, Variant fallback)
    {
        Variant stored = state.GetValue(Section, key, fallback);
        if (stored.VariantType != type)
            throw new InvalidDataException($"Expected {type} at {Section}/{key}, found {stored.VariantType}.");
        return stored;
    }

    internal void Write(ConfigFile state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.SetValue(Section, HookModeKey, (int)HookMode);
        state.SetValue(Section, MouseSensitivityKey, MouseSensitivity);
        state.SetValue(Section, PadSensitivityKey, PadSensitivity);
        state.SetValue(Section, InvertMouseKey, InvertMouseY);
        state.SetValue(Section, InvertPadKey, InvertPadY);
        state.SetValue(Section, PadLookDeadzoneKey, PadLookDeadzone);
        state.SetValue(Section, PadMovementDeadzoneKey, PadMovementDeadzone);
    }
}
