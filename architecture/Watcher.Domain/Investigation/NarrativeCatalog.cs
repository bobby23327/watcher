#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Watcher.Domain.Investigation;

public sealed class NarrativeCatalog
{
    public const int SupportedSchemaVersion = 1;
    private const string BuiltInVoiceLocale = "en";
    private const double BuiltInRemarkCooldownSeconds = 90;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record FactsJson(int SchemaVersion, ImmutableArray<FactDefinition> Facts);
    private sealed record TransmissionsJson(int SchemaVersion, string DefaultVoiceLocale, ImmutableArray<TransmissionJson> Transmissions)
    {
        public ImmutableArray<RemarkGroupDefinition> RemarkGroups { get; init; } = [];
    }

    private sealed record TransmissionJson(
        string Id, int Act, string Channel, string SpeakerKey, string? FactOnComplete,
        string? SourceId, Dictionary<string, VoiceJson?>? Voices);
    private sealed record VoiceJson(string? AudioPath, string Status, ImmutableArray<CueJson> Cues);
    private sealed record CueJson([property: JsonRequired] double StartSeconds, double EndSeconds, string TextKey);

    private sealed record MusicJson(int SchemaVersion, ImmutableArray<MusicRecordJson> Records, ImmutableArray<MusicStemJson> Stems);
    private sealed record MusicRecordJson(
        string Id, string TitleKey, string? AudioPath, string DiegeticSource, string UnlockLocation, string Status);
    private sealed record MusicStemJson(
        string Id, string Trigger, string? AudioPath, [property: JsonRequired] bool Loop,
        [property: JsonRequired] float FadeInSeconds, [property: JsonRequired] float FadeOutSeconds, string Status);

    public static NarrativeCatalog Default { get; } = CreateDefault();

    public string DefaultVoiceLocale { get; }
    public ImmutableDictionary<string, FactDefinition> Facts { get; }
    public ImmutableDictionary<string, TransmissionDefinition> Transmissions { get; }
    public ImmutableDictionary<string, RemarkGroupDefinition> RemarkGroups { get; }

    private NarrativeCatalog(
        string defaultVoiceLocale, ImmutableDictionary<string, FactDefinition> facts,
        ImmutableDictionary<string, TransmissionDefinition> transmissions, ImmutableDictionary<string, RemarkGroupDefinition> remarkGroups)
    {
        DefaultVoiceLocale = defaultVoiceLocale;
        Facts = facts;
        Transmissions = transmissions;
        RemarkGroups = remarkGroups;
    }

    public FactDefinition RequireFact(string id) => Facts[id];

    public bool TryGetFact(string id, [NotNullWhen(true)] out FactDefinition? fact) => Facts.TryGetValue(id, out fact);

    public TransmissionDefinition RequireTransmission(string id) => Transmissions[id];

    public bool TryGetTransmission(string id, [NotNullWhen(true)] out TransmissionDefinition? transmission) =>
        Transmissions.TryGetValue(id, out transmission);

    public RemarkGroupDefinition RequireRemarkGroup(string kind) => RemarkGroups[kind];

    public bool TryGetRemarkGroup(string kind, [NotNullWhen(true)] out RemarkGroupDefinition? group) =>
        RemarkGroups.TryGetValue(kind, out group);

    public bool IsKnownFactSource(string id, string sourceId) =>
        id is not null && TryGetFact(id, out var fact) && fact.SourceId == sourceId;

    public static NarrativeCatalog FromJson(string factsCatalogJson, string transmissionsJson)
    {
        var factsData = ReadJson<FactsJson>(factsCatalogJson, "Facts catalog");
        ValidateSchema(factsData.SchemaVersion, "Facts catalog");
        var facts = IndexById(ReadArray(factsData.Facts, "facts").Select(ValidateFact), fact => fact.Id, "fact");
        ValidatePrerequisites(facts);

        var transmissionData = ReadJson<TransmissionsJson>(transmissionsJson, "Transmissions catalog");
        ValidateSchema(transmissionData.SchemaVersion, "Transmissions catalog");
        string locale = TransmissionDefinition.NormalizeLocale(RequireText(transmissionData.DefaultVoiceLocale, "defaultVoiceLocale"));
        var transmissions = IndexById(ReadArray(transmissionData.Transmissions, "transmissions")
            .Select(transmission => ReadTransmission(transmission, locale, facts)), transmission => transmission.Id, "transmission");
        var lineIds = new HashSet<string>(StringComparer.Ordinal);
        var groups = IndexById(ReadArray(transmissionData.RemarkGroups, "remarkGroups")
            .Select(group => ValidateRemarkGroup(group, transmissions, lineIds)), group => group.Kind, "remark group");
        return new(locale, facts, transmissions, groups);
    }

    public static MusicCatalog ParseMusicCatalog(string musicCatalogJson)
    {
        var data = ReadJson<MusicJson>(musicCatalogJson, "Music catalog");
        ValidateSchema(data.SchemaVersion, "Music catalog");
        var records = RequireUnique(ReadArray(data.Records, "records").Select(ReadMusicRecord), record => record.Id, "music record");
        var stems = RequireUnique(ReadArray(data.Stems, "stems").Select(ReadMusicStem), stem => stem.Id, "music stem");
        return new(data.SchemaVersion, records.ToImmutableArray(), stems.ToImmutableArray());
    }

    private static FactDefinition ValidateFact(FactDefinition fact)
    {
        string id = RequireText(fact.Id, "Fact id");
        string context = $"Fact '{id}'";
        if (fact.Act < 1) throw new InvalidDataException($"{context} needs an act of at least 1.");
        RequireText(fact.SourceId, $"{context} sourceId");
        RequireText(fact.LocationId, $"{context} locationId");
        RequireText(fact.TitleKey, $"{context} titleKey");
        RequireText(fact.SourceKey, $"{context} sourceKey");
        RequireText(fact.BodyKey, $"{context} bodyKey");
        RequireText(fact.ArtPath, $"{context} artPath");
        foreach (string prerequisite in ReadArray(fact.Requires, $"{context} requires"))
            RequireText(prerequisite, $"{context} prerequisite id");
        return fact;
    }

    private static void ValidatePrerequisites(ImmutableDictionary<string, FactDefinition> facts)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<(string Id, bool Completing)>();
        foreach (string id in facts.Keys)
        {
            pending.Push((id, false));
            while (pending.TryPop(out var visit))
            {
                if (visit.Completing)
                {
                    visiting.Remove(visit.Id);
                    visited.Add(visit.Id);
                    continue;
                }
                if (visited.Contains(visit.Id)) continue;
                if (!visiting.Add(visit.Id))
                    throw new InvalidDataException($"Fact prerequisite cycle at '{visit.Id}'.");
                pending.Push((visit.Id, true));
                foreach (string prerequisite in facts[visit.Id].Requires)
                {
                    if (!facts.ContainsKey(prerequisite))
                        throw new InvalidDataException($"Fact '{visit.Id}' requires unknown fact '{prerequisite}'.");
                    pending.Push((prerequisite, false));
                }
            }
        }
    }

    private static TransmissionDefinition ReadTransmission(
        TransmissionJson transmission, string defaultLocale, ImmutableDictionary<string, FactDefinition> facts)
    {
        string id = RequireText(transmission.Id, "Transmission id");
        string context = $"Transmission '{id}'";
        if (transmission.Act < 1) throw new InvalidDataException($"{context} needs an act of at least 1.");
        string speaker = RequireText(transmission.SpeakerKey, $"{context} speakerKey");
        var channel = ParseChannel(transmission.Channel, context);
        string? factId = transmission.FactOnComplete is "" ? null : transmission.FactOnComplete;
        if (factId is not null && !facts.ContainsKey(factId))
            throw new InvalidDataException($"{context} refers to unknown fact '{factId}'.");
        var voices = ReadVoices(transmission.Voices, channel, context);
        if (!voices.ContainsKey(defaultLocale))
            throw new InvalidDataException($"{context} is missing the default voice locale '{defaultLocale}'.");
        string? sourceId = transmission.SourceId is "" ? null : transmission.SourceId;
        return new(id, transmission.Act, channel, speaker, factId, sourceId, voices);
    }

    private static ImmutableDictionary<string, VoiceTrackDefinition> ReadVoices(
        Dictionary<string, VoiceJson?>? entries, TransmissionChannel channel, string context)
    {
        if (entries is null) throw new InvalidDataException($"{context} requires voices.");
        var voices = ImmutableDictionary.CreateBuilder<string, VoiceTrackDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, entry) in entries)
        {
            string locale = TransmissionDefinition.NormalizeLocale(RequireText(key, $"{context} voice locale"));
            string voiceContext = $"{context} voice '{locale}'";
            if (entry is null) throw new InvalidDataException($"{voiceContext} requires a definition.");
            var status = ParseStatus(entry.Status, voiceContext);
            bool needsAudio = status == VoiceAssetStatus.InUse && channel != TransmissionChannel.KeeperRemark;
            string audio = ReadAudioPath(entry.AudioPath, needsAudio, voiceContext);
            var voice = new VoiceTrackDefinition(locale, audio, status, ReadCues(entry.Cues, voiceContext));
            if (!voices.TryAdd(locale, voice)) throw new InvalidDataException($"Duplicate {voiceContext}.");
        }
        return voices.ToImmutable();
    }

    private static ImmutableArray<SubtitleCueDefinition> ReadCues(ImmutableArray<CueJson> entries, string context)
    {
        var cues = ImmutableArray.CreateBuilder<SubtitleCueDefinition>(ReadArray(entries, $"{context} cues").Length);
        double previousEnd = 0;
        foreach (var cue in entries)
        {
            if (!double.IsFinite(cue.StartSeconds) || !double.IsFinite(cue.EndSeconds) ||
                cue.StartSeconds < previousEnd || cue.EndSeconds <= cue.StartSeconds)
                throw new InvalidDataException($"{context} has an invalid range for cue {cues.Count + 1}.");
            string textKey = RequireText(cue.TextKey, $"{context} cue {cues.Count + 1} textKey");
            cues.Add(new(cue.StartSeconds, cue.EndSeconds, textKey));
            previousEnd = cue.EndSeconds;
        }
        return cues.MoveToImmutable();
    }

    private static RemarkGroupDefinition ValidateRemarkGroup(
        RemarkGroupDefinition group, ImmutableDictionary<string, TransmissionDefinition> transmissions, HashSet<string> lineIds)
    {
        string kind = RequireText(group.Kind, "Remark group kind");
        if (!double.IsFinite(group.CooldownSeconds) || group.CooldownSeconds <= 0)
            throw new InvalidDataException($"Remark group '{kind}' needs a positive cooldown.");
        if (group.CalmLines.IsDefaultOrEmpty)
            throw new InvalidDataException($"Remark group '{kind}' requires at least one calm line.");
        foreach (var line in ReadArray(group.CalmLines, $"Remark group '{kind}' calmLines"))
            ValidateRemarkLine(line, kind, transmissions, lineIds);
        if (group.InjuredLine is { } injured) ValidateRemarkLine(injured, kind, transmissions, lineIds);
        if (group.StoryUrgentLine is { } urgent) ValidateRemarkLine(urgent, kind, transmissions, lineIds);
        return group;
    }

    private static void ValidateRemarkLine(
        RemarkLineDefinition line, string group, ImmutableDictionary<string, TransmissionDefinition> transmissions, HashSet<string> lineIds)
    {
        string id = RequireText(line.Id, $"Remark group '{group}' line id");
        if (!lineIds.Add(id)) throw new InvalidDataException($"Duplicate remark line '{id}'.");
        if (line.TextKey is null) throw new InvalidDataException($"Remark line '{id}' requires a textKey.");
        if (line.TransmissionId is { } transmissionId && !transmissions.ContainsKey(transmissionId))
            throw new InvalidDataException($"Remark line '{id}' refers to unknown transmission '{line.TransmissionId}'.");
    }

    private static MusicRecordDefinition ReadMusicRecord(MusicRecordJson record)
    {
        string id = RequireText(record.Id, "Music record id");
        string context = $"Music record '{id}'";
        var status = ParseStatus(record.Status, context);
        return new(id, RequireText(record.TitleKey, $"{context} titleKey"),
            ReadAudioPath(record.AudioPath, status == VoiceAssetStatus.InUse, context),
            RequireText(record.DiegeticSource, $"{context} diegeticSource"),
            RequireText(record.UnlockLocation, $"{context} unlockLocation"), status);
    }

    private static MusicStemDefinition ReadMusicStem(MusicStemJson stem)
    {
        string id = RequireText(stem.Id, "Music stem id");
        string context = $"Music stem '{id}'";
        if (!float.IsFinite(stem.FadeInSeconds) || stem.FadeInSeconds < 0 ||
            !float.IsFinite(stem.FadeOutSeconds) || stem.FadeOutSeconds < 0)
            throw new InvalidDataException($"{context} needs nonnegative fade durations.");
        var status = ParseStatus(stem.Status, context);
        return new(id, RequireText(stem.Trigger, $"{context} trigger"),
            ReadAudioPath(stem.AudioPath, status == VoiceAssetStatus.InUse, context),
            stem.Loop, stem.FadeInSeconds, stem.FadeOutSeconds, status);
    }

    private static TransmissionChannel ParseChannel(string? channel, string context) => channel?.ToLowerInvariant() switch
    {
        "station_radio" or "stationradio" => TransmissionChannel.StationRadio,
        "handheld_radio" or "handheldradio" => TransmissionChannel.HandheldRadio,
        "field_tape" or "fieldtape" => TransmissionChannel.FieldTape,
        "keeper_remark" or "keeperremark" => TransmissionChannel.KeeperRemark,
        _ => throw new InvalidDataException($"{context} has an invalid channel '{channel}'."),
    };

    private static VoiceAssetStatus ParseStatus(string? status, string context) => status?.ToLowerInvariant() switch
    {
        "in_use" or "inuse" => VoiceAssetStatus.InUse,
        "planned" => VoiceAssetStatus.Planned,
        _ => throw new InvalidDataException($"{context} has an invalid asset status '{status}'."),
    };

    private static string ReadAudioPath(string? audioPath, bool required, string context) =>
        required ? RequireText(audioPath, $"{context} audioPath") : audioPath ?? string.Empty;

    private static T ReadJson<T>(string json, string context) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException($"{context} JSON is empty.");
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                ?? throw new InvalidDataException($"{context} requires a JSON object.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{context} contains invalid JSON.", error);
        }
    }

    private static void ValidateSchema(int version, string context)
    {
        if (version != SupportedSchemaVersion)
            throw new InvalidDataException($"{context} schema version {version} is unsupported. Expected {SupportedSchemaVersion}.");
    }

    private static ImmutableArray<T> ReadArray<T>(ImmutableArray<T> entries, string field) where T : class
    {
        if (entries.IsDefault) throw new InvalidDataException($"{field} requires an array.");
        foreach (T entry in entries)
            if (entry is null) throw new InvalidDataException($"{field} cannot contain null entries.");
        return entries;
    }

    private static string RequireText(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidDataException($"{field} is required.") : value;

    private static ImmutableDictionary<string, T> IndexById<T>(IEnumerable<T> entries, Func<T, string> identity, string kind) =>
        RequireUnique(entries, identity, kind).ToImmutableDictionary(identity, StringComparer.Ordinal);

    private static IEnumerable<T> RequireUnique<T>(IEnumerable<T> entries, Func<T, string> identity, string kind)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (T entry in entries)
        {
            string id = identity(entry);
            if (!ids.Add(id)) throw new InvalidDataException($"Duplicate {kind} '{id}'.");
            yield return entry;
        }
    }

    private static NarrativeCatalog CreateDefault()
    {
        const string speaker = "UI_STATION_SEVEN";
        var fact = new FactDefinition(InvestigationJournal.StationSevenCallSignId, 1, InvestigationJournal.WatchReceiverSource,
            "watch_station", "UI_STATION_SEVEN_FACT_TITLE", speaker, "UI_STATION_SEVEN_FACT_BODY",
            "res://game/ui/story/station_no_7.webp", []);
        var voice = new VoiceTrackDefinition(BuiltInVoiceLocale, "res://game/narrative/voice/station_seven_en.wav", VoiceAssetStatus.InUse,
            [new(0.23, 3.86, "RADIO_STATION_07_RADIO_CHECK")]);
        var voices = ImmutableDictionary.Create<string, VoiceTrackDefinition>(StringComparer.OrdinalIgnoreCase).Add(voice.Locale, voice);
        var transmission = new TransmissionDefinition("station-07.radio-check", fact.Act, TransmissionChannel.StationRadio, speaker,
            fact.Id, fact.SourceId, voices);
        return new(BuiltInVoiceLocale, ImmutableDictionary<string, FactDefinition>.Empty.Add(fact.Id, fact),
            ImmutableDictionary<string, TransmissionDefinition>.Empty.Add(transmission.Id, transmission), DefaultRemarkGroups());
    }

    private static ImmutableDictionary<string, RemarkGroupDefinition> DefaultRemarkGroups()
    {
        var boundary = new RemarkGroupDefinition("VoyageBoundary", BuiltInRemarkCooldownSeconds,
            [new("voyage-boundary.01", "UI_KEEPER_REMARK_BOUNDARY_CALM"),
             new("voyage-boundary.02", "UI_KEEPER_REMARK_BOUNDARY_CALM_2"),
             new("voyage-boundary.03", "UI_KEEPER_REMARK_BOUNDARY_CALM_3")],
            new("voyage-boundary.injured", "UI_KEEPER_REMARK_BOUNDARY_HURT"),
            new("voyage-boundary.urgent", "UI_KEEPER_REMARK_BOUNDARY_STORY"));
        var magnetic = new RemarkGroupDefinition("MagneticAnomaly", BuiltInRemarkCooldownSeconds,
            [new("magnetic-anomaly.01", string.Empty), new("magnetic-anomaly.02", string.Empty)], null, null);
        return ImmutableDictionary<string, RemarkGroupDefinition>.Empty.Add(boundary.Kind, boundary).Add(magnetic.Kind, magnetic);
    }
}
