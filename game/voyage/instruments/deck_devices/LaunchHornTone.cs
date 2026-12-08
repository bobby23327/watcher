using Godot;
using System;

internal static class LaunchHornTone
{
    private const string DirectPath = "res://game/voyage/instruments/deck_devices/audio/launch_horn_direct.wav";
    private const string ReflectedPath = "res://game/voyage/instruments/deck_devices/audio/launch_horn_reflected.wav";

    internal static (AudioStreamWav Direct, AudioStreamWav Reflected) Build() =>
        (LoadUnique(DirectPath), LoadUnique(ReflectedPath));

    private static AudioStreamWav LoadUnique(string path)
    {
        using var loaded = GD.Load<AudioStreamWav>(path)
            ?? throw new InvalidOperationException($"Missing launch horn audio '{path}'.");
        // Callers and tests may dispose the returned pair, so hand out a lightweight copy.
        return (AudioStreamWav)loaded.Duplicate();
    }
}
