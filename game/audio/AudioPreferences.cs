using System;

internal enum AudioDynamicRange { Natural, Night }

internal readonly record struct AudioPreferences(
    float Master, float Ambience, float Effects, float Dialogue, float Music, AudioDynamicRange DynamicRange, bool Captions)
{
    internal static AudioPreferences Defaults { get; } = new(1f, 1f, 1f, 1f, 1f, AudioDynamicRange.Natural, true);
    internal static AudioPreferences Current { get; private set; } = Defaults;
    internal static event Action<AudioPreferences> Changed;

    internal static void Apply(AudioPreferences preferences)
    {
        ValidateLevel(preferences.Master, nameof(Master));
        ValidateLevel(preferences.Ambience, nameof(Ambience));
        ValidateLevel(preferences.Effects, nameof(Effects));
        ValidateLevel(preferences.Dialogue, nameof(Dialogue));
        ValidateLevel(preferences.Music, nameof(Music));
        if (!Enum.IsDefined(preferences.DynamicRange))
            throw new ArgumentOutOfRangeException(nameof(preferences), preferences.DynamicRange, "Invalid audio dynamic range.");
        if (preferences == Current) return;
        Current = preferences;
        Changed?.Invoke(preferences);
    }

    private static void ValidateLevel(float level, string parameter)
    {
        if (!float.IsFinite(level) || level is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(parameter, level, "Volume must be within [0, 1].");
    }
}
