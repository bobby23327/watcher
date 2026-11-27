using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal readonly record struct DebugCameraShortcut(Key Key, DebugCameraShortcut.Modifier Modifiers)
{
    internal enum Modifier { Shift, Ctrl, CtrlShift }

    internal static readonly Modifier[] Columns = Enum.GetValues<Modifier>();
    internal string Id => $"{Modifiers}{Key}";
    internal string Label => $"{ModifierLabel(Modifiers)}+{Key}";

    internal static string ModifierLabel(Modifier modifier) => modifier == Modifier.CtrlShift ? "Ctrl+Shift" : modifier.ToString();

    internal static bool IsFunctionKey(Key key) => key is >= Key.F1 and <= Key.F12;

    internal static bool TryRead(Key key, InputEventKey keyboard, out DebugCameraShortcut shortcut)
    {
        shortcut = default;
        if (!IsFunctionKey(key) || keyboard.AltPressed || keyboard.MetaPressed ||
            (!keyboard.ShiftPressed && !keyboard.CtrlPressed)) return false;
        var modifier = keyboard.CtrlPressed
            ? (keyboard.ShiftPressed ? Modifier.CtrlShift : Modifier.Ctrl)
            : Modifier.Shift;
        shortcut = new(key, modifier);
        return true;
    }
}

internal sealed class DebugCameraShortcuts
{
    internal const string DefaultPath = "user://debug-camera-shortcuts.cfg";
    private const string Section = "shortcuts";
    private readonly string _path;
    private readonly Dictionary<DebugCameraShortcut, Target> _bindings = new();

    internal abstract record Target;
    internal sealed record Preset(string Id) : Target;
    internal sealed record Saved(DebugCameraPose Pose) : Target;

    internal DebugCameraShortcuts(string path)
    {
        _path = ProjectSettings.GlobalizePath(path);
        using var config = new ConfigFile();
        Load(config);
        for (Key key = Key.F1; key <= Key.F12; key++)
            foreach (var modifier in DebugCameraShortcut.Columns)
            {
                var shortcut = new DebugCameraShortcut(key, modifier);
                if (config.HasSectionKey(Section, shortcut.Id))
                    _bindings.Add(shortcut, Read(config.GetValue(Section, shortcut.Id), shortcut));
            }
    }

    internal Target Get(DebugCameraShortcut shortcut) => _bindings.GetValueOrDefault(shortcut);

    internal void Assign(DebugCameraShortcut shortcut, Target target)
    {
        using var config = new ConfigFile();
        Load(config);
        if (target != null) config.SetValue(Section, shortcut.Id, Encode(target));
        else if (config.HasSectionKey(Section, shortcut.Id)) config.EraseSectionKey(Section, shortcut.Id);
        else
        {
            _bindings.Remove(shortcut);
            return;
        }
        Save(config);
        if (target == null) _bindings.Remove(shortcut);
        else _bindings[shortcut] = target;
    }

    private void Load(ConfigFile config)
    {
        var result = config.Load(_path);
        if (result is not (Error.Ok or Error.FileNotFound))
            throw new IOException($"Cannot load camera shortcuts from '{_path}': {result}.");
    }

    private void Save(ConfigFile config)
    {
        string pending = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(pending, config.EncodeToText());
            File.Move(pending, _path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    private static Variant Encode(Target target) => target switch
    {
        Preset preset => preset.Id,
        Saved saved when saved.Pose.IsValid => new Godot.Collections.Dictionary<string, Variant>
        {
            ["transform"] = saved.Pose.StationTransform,
            ["fov"] = saved.Pose.Fov,
            ["near"] = saved.Pose.Near,
            ["far"] = saved.Pose.Far,
            ["aspect"] = (int)saved.Pose.KeepAspect
        },
        _ => throw new ArgumentException("Invalid camera shortcut target.", nameof(target))
    };

    private static Target Read(Variant value, DebugCameraShortcut shortcut)
    {
        if (value.VariantType == Variant.Type.String && !string.IsNullOrWhiteSpace(value.AsString()))
            return new Preset(value.AsString());
        if (value.VariantType == Variant.Type.Dictionary && ReadPose(value.AsGodotDictionary()) is { IsValid: true } pose)
            return new Saved(pose);
        throw new InvalidDataException($"Invalid camera shortcut for {shortcut.Label}.");
    }

    private static DebugCameraPose ReadPose(Godot.Collections.Dictionary values) =>
        new(ReadValue(values, "transform", Variant.Type.Transform3D).AsTransform3D(),
            ReadValue(values, "fov", Variant.Type.Float).AsSingle(),
            ReadValue(values, "near", Variant.Type.Float).AsSingle(),
            ReadValue(values, "far", Variant.Type.Float).AsSingle(),
            (Camera3D.KeepAspectEnum)ReadValue(values, "aspect", Variant.Type.Int).AsInt32());

    private static Variant ReadValue(Godot.Collections.Dictionary values, string key, Variant.Type type) =>
        values.TryGetValue(key, out var value) && value.VariantType == type
            ? value : throw new InvalidDataException($"Camera shortcut pose needs a {type} value for '{key}'.");
}
