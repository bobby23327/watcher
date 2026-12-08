#nullable enable
using System;
using System.Collections.Immutable;

namespace Watcher.Domain.Investigation;

public enum TransmissionChannel { StationRadio = 1, HandheldRadio = 2, FieldTape = 3, KeeperRemark = 4 }

public enum VoiceAssetStatus { InUse = 1, Planned = 2 }

public sealed record SubtitleCueDefinition(double StartSeconds, double EndSeconds, string TextKey);

public sealed record VoiceTrackDefinition(
    string Locale, string AudioPath, VoiceAssetStatus Status, ImmutableArray<SubtitleCueDefinition> Cues)
{
    public SubtitleCueDefinition? CueAt(double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds) || Cues.IsDefaultOrEmpty) return null;
        foreach (var cue in Cues)
            if (seconds >= cue.StartSeconds && seconds <= cue.EndSeconds) return cue;
        return null;
    }
}

public sealed record TransmissionDefinition(
    string Id, int Act, TransmissionChannel Channel, string SpeakerKey, string? FactOnComplete,
    string? SourceId, ImmutableDictionary<string, VoiceTrackDefinition> Voices)
{
    public VoiceTrackDefinition ResolveVoice(string? requestedLocale, string defaultVoiceLocale)
    {
        string locale = NormalizeLocale(requestedLocale);
        if (FindVoice(locale) is { } exact) return exact;
        int separator = locale.IndexOf('_');
        if (separator > 0 && FindVoice(locale[..separator]) is { } primary) return primary;
        return FindVoice(NormalizeLocale(defaultVoiceLocale))
            ?? throw new InvalidOperationException($"Transmission '{Id}' has no voice for '{requestedLocale}' or default '{defaultVoiceLocale}'.");
    }

    internal static string NormalizeLocale(string? locale) => locale?.Trim().Replace('-', '_') ?? string.Empty;

    private VoiceTrackDefinition? FindVoice(string locale)
    {
        if (locale.Length == 0) return null;
        if (Voices.TryGetValue(locale, out var voice)) return voice;
        foreach (var (key, candidate) in Voices)
            if (string.Equals(NormalizeLocale(key), locale, StringComparison.OrdinalIgnoreCase)) return candidate;
        return null;
    }
}

public sealed record RemarkLineDefinition(string Id, string TextKey, string? TransmissionId = null);

public sealed record RemarkGroupDefinition(
    string Kind, double CooldownSeconds, ImmutableArray<RemarkLineDefinition> CalmLines,
    RemarkLineDefinition? InjuredLine, RemarkLineDefinition? StoryUrgentLine);

public sealed record FactDefinition(
    string Id, int Act, string SourceId, string LocationId, string TitleKey, string SourceKey,
    string BodyKey, string ArtPath, ImmutableArray<string> Requires);

public sealed record MusicRecordDefinition(
    string Id, string TitleKey, string AudioPath, string DiegeticSource, string UnlockLocation, VoiceAssetStatus Status);

public sealed record MusicStemDefinition(
    string Id, string Trigger, string AudioPath, bool Loop, float FadeInSeconds, float FadeOutSeconds, VoiceAssetStatus Status);

public sealed record MusicCatalog(
    int SchemaVersion, ImmutableArray<MusicRecordDefinition> Records, ImmutableArray<MusicStemDefinition> Stems);
