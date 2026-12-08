#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Watcher.Domain.Investigation;
using FileAccess = Godot.FileAccess;
using Translations = Godot.Collections.Array<Godot.Translation>;

internal static class NarrativeCatalogLoader
{
    internal const string FactsPath = "res://game/narrative/data/narrative_catalog.json";
    internal const string TransmissionsPath = "res://game/narrative/data/transmissions.json";
    internal const string MusicPath = "res://game/narrative/data/music_catalog.json";
    internal const string ObjectivesPath = "res://game/narrative/data/objectives.csv";
    private const double CueEndToleranceSeconds = 0.05d;
    private static readonly object CatalogLock = new();
    private static readonly HashSet<string> KnownObjectivePhases =
        new(Enum.GetNames<EvacuationPhase>(), StringComparer.Ordinal);
    private static NarrativeCatalog? _catalog;
    private static ObjectiveCatalog? _objectives;

    internal static NarrativeCatalog Load()
    {
        lock (CatalogLock) return _catalog ??= ReadCatalog();
    }

    internal static NarrativeCatalog ReloadForTests()
    {
        lock (CatalogLock)
        {
            _objectives = null;
            return _catalog = ReadCatalog();
        }
    }

    internal static ObjectiveCatalog LoadObjectives()
    {
        lock (CatalogLock) return _objectives ??= ReadObjectives();
    }

    internal static ObjectiveCatalog ReloadObjectivesForTests()
    {
        lock (CatalogLock) return _objectives = ReadObjectives();
    }

    internal static MusicCatalog LoadMusic() => NarrativeCatalog.ParseMusicCatalog(ReadRequired(MusicPath));

    private static NarrativeCatalog ReadCatalog()
    {
        var catalog = NarrativeCatalog.FromJson(ReadRequired(FactsPath), ReadRequired(TransmissionsPath));
        InvestigationJournal.RegisterActiveCatalog(catalog);
        return catalog;
    }

    private static ObjectiveCatalog ReadObjectives()
    {
        var catalog = _catalog ??= ReadCatalog();
        var knownFacts = new HashSet<string>(catalog.Facts.Keys, StringComparer.Ordinal);
        return ObjectiveCatalog.ParseCsv(ReadRequired(ObjectivesPath), KnownObjectivePhases, knownFacts);
    }

    private static string ReadRequired(string path)
    {
        if (!FileAccess.FileExists(path)) throw new FileNotFoundException($"Missing narrative table '{path}'.", path);
        string json = FileAccess.GetFileAsString(path);
        var error = FileAccess.GetOpenError();
        if (error != Error.Ok) throw new IOException($"Cannot read narrative table '{path}' ({error}).");
        return json;
    }

    internal static void ValidateRuntimeAssets(NarrativeCatalog catalog, MusicCatalog music)
    {
        var translations = TranslationServer.FindTranslations(TranslationServer.GetLocale(), exact: true);
        foreach (var fact in catalog.Facts.Values)
        {
            ValidateText(fact.TitleKey, translations);
            ValidateText(fact.SourceKey, translations);
            ValidateText(fact.BodyKey, translations);
            RequireResource(fact.ArtPath);
        }
        foreach (var transmission in catalog.Transmissions.Values) ValidateTransmission(transmission, translations);
        foreach (var group in catalog.RemarkGroups.Values) ValidateRemarks(group, translations);
        foreach (var record in music.Records)
        {
            ValidateText(record.TitleKey, translations);
            if (record.Status == VoiceAssetStatus.InUse) RequireResource(record.AudioPath);
        }
        foreach (var stem in music.Stems)
            if (stem.Status == VoiceAssetStatus.InUse) RequireResource(stem.AudioPath);
        ValidateObjectives(LoadObjectives());
    }

    private static void ValidateObjectives(ObjectiveCatalog objectives)
    {
        string locale = TranslationServer.GetLocale();
        foreach (var entry in objectives.Entries.Values)
        {
            string formatted = EvacuationSideHints.FormatControls(entry.ResolveText(locale));
            if (string.IsNullOrWhiteSpace(formatted) || formatted.IndexOf('{') >= 0)
                throw new InvalidOperationException($"Objective '{entry.Id}' has blank text or unresolved placeholder in '{locale}': '{formatted}'.");
        }
    }

    private static void ValidateTransmission(TransmissionDefinition transmission, Translations translations)
    {
        ValidateText(transmission.SpeakerKey, translations);
        foreach (var track in transmission.Voices.Values)
        {
            foreach (var cue in track.Cues) ValidateText(cue.TextKey, translations);
            if (track.Status != VoiceAssetStatus.InUse) continue;
            RequireResource(track.AudioPath);
            if (ResourceLoader.Load(track.AudioPath) is not AudioStream voice)
                throw new InvalidOperationException($"Narrative voice '{track.AudioPath}' must load as an audio stream.");
            ValidateCueBounds(track, voice);
        }
    }

    private static void ValidateRemarks(RemarkGroupDefinition group, Translations translations)
    {
        foreach (var line in group.CalmLines)
            if (!string.IsNullOrEmpty(line.TextKey)) ValidateText(line.TextKey, translations);
        if (group.InjuredLine is { } injured && !string.IsNullOrEmpty(injured.TextKey))
            ValidateText(injured.TextKey, translations);
        if (group.StoryUrgentLine is { } urgent && !string.IsNullOrEmpty(urgent.TextKey))
            ValidateText(urgent.TextKey, translations);
    }

    private static void ValidateText(string key, Translations translations)
    {
        using StringName message = key;
        foreach (var translation in translations)
        {
            using var value = translation.GetMessage(message);
            if (value == message || string.IsNullOrWhiteSpace(value.ToString())) continue;
            if (string.IsNullOrWhiteSpace(UiText.Label(message)))
                throw new InvalidOperationException($"UI translation '{key}' is blank.");
            return;
        }
        throw new InvalidOperationException($"Missing UI translation '{key}' in '{TranslationServer.GetLocale()}'.");
    }

    private static void RequireResource(string path)
    {
        if (!ResourceLoader.Exists(path)) throw new FileNotFoundException($"Missing narrative resource '{path}'.", path);
    }

    internal static void ValidateCueBounds(VoiceTrackDefinition track, AudioStream voice)
    {
        double length = voice.GetLength();
        if (!double.IsFinite(length) || length <= 0d)
            throw new InvalidOperationException($"Invalid audio length for '{track.AudioPath}'.");
        if (track.Cues.IsEmpty) return;
        double firstStart = track.Cues[0].StartSeconds;
        double lastEnd = track.Cues[^1].EndSeconds;
        if (!(firstStart >= 0d && firstStart < length && lastEnd > firstStart && lastEnd <= length + CueEndToleranceSeconds))
            throw new InvalidOperationException($"Subtitle timing for '{track.AudioPath}' must fit the {length:F3}s recording.");
    }
}
