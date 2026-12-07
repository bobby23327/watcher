#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using Watcher.Domain.Environment;

namespace Watcher.Domain.Investigation;

public sealed record InvestigationFact(string Id, string Source, int StoryMinuteOfDay);

public sealed record InvestigationFactDiscovered(InvestigationFact Fact);

public sealed class InvestigationJournal
{
    public const string StationSevenCallSignId = "station-07.callsign";
    public const string WatchReceiverSource = "watch-04.receiver";
    private const int MinutesPerDay = IslandTime.HoursPerDay * 60;
    private readonly NarrativeCatalog? _catalog;

    public static NarrativeCatalog ActiveCatalog { get; private set; } = NarrativeCatalog.Default;

    public NarrativeCatalog Catalog => _catalog ?? ActiveCatalog;
    public ImmutableArray<InvestigationFact> Facts { get; private set; } = [];
    public event Action<InvestigationFactDiscovered>? FactDiscovered;

    public InvestigationJournal() { }

    public InvestigationJournal(NarrativeCatalog catalog) =>
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public static void RegisterActiveCatalog(NarrativeCatalog catalog) =>
        ActiveCatalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public bool Contains(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var fact in Facts)
            if (fact.Id == id) return true;
        return false;
    }

    public bool RecordStationSeven(int storyMinuteOfDay) =>
        RecordFact(StationSevenCallSignId, WatchReceiverSource, storyMinuteOfDay);

    public bool ArePrerequisitesMet(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!Catalog.TryGetFact(id, out var definition))
            throw new ArgumentException($"Unknown investigation fact '{id}'.", nameof(id));
        return ArePrerequisitesMet(definition);
    }

    private bool ArePrerequisitesMet(FactDefinition definition)
    {
        foreach (string prerequisite in definition.Requires)
            if (!Contains(prerequisite)) return false;
        return true;
    }

    public bool RecordFact(string id, string source, int storyMinuteOfDay)
    {
        if (!IsStoryMinute(storyMinuteOfDay))
            throw new ArgumentOutOfRangeException(nameof(storyMinuteOfDay));
        var catalog = Catalog;
        if (!catalog.IsKnownFactSource(id, source))
            throw new ArgumentException($"Source '{source}' does not identify investigation fact '{id}'.", nameof(source));
        if (Contains(id) || !ArePrerequisitesMet(catalog.RequireFact(id))) return false;
        var fact = new InvestigationFact(id, source, storyMinuteOfDay);
        Facts = Facts.Add(fact);
        FactDiscovered?.Invoke(new(fact));
        return true;
    }

    public void Restore(ImmutableArray<InvestigationFact> facts)
    {
        ValidateSnapshot(facts, Catalog);
        Facts = facts;
    }

    public static void ValidateSnapshot(ImmutableArray<InvestigationFact> facts) => ValidateSnapshot(facts, ActiveCatalog);

    public static void ValidateSnapshot(ImmutableArray<InvestigationFact> facts, bool enforcePrerequisites) =>
        ValidateSnapshot(facts, ActiveCatalog, enforcePrerequisites);

    public static void ValidateSnapshot(ImmutableArray<InvestigationFact> facts, NarrativeCatalog catalog) =>
        ValidateSnapshot(facts, catalog, enforcePrerequisites: false);

    public static void ValidateSnapshot(ImmutableArray<InvestigationFact> facts, NarrativeCatalog catalog,
        bool enforcePrerequisites)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (facts.IsDefault) throw new InvalidDataException("Investigation facts must be initialized.");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in facts)
        {
            if (fact is null || !catalog.IsKnownFactSource(fact.Id, fact.Source))
                throw new InvalidDataException("Unknown investigation fact or source.");
            if (!IsStoryMinute(fact.StoryMinuteOfDay))
                throw new InvalidDataException("An investigation fact needs a valid story minute.");
            if (!identities.Add(fact.Id))
                throw new InvalidDataException($"Duplicate investigation fact '{fact.Id}'.");
        }
        if (enforcePrerequisites) ValidatePrerequisites(catalog, identities);
    }

    private static void ValidatePrerequisites(NarrativeCatalog catalog, HashSet<string> identities)
    {
        foreach (string id in identities)
            foreach (string prerequisite in catalog.RequireFact(id).Requires)
                if (!identities.Contains(prerequisite))
                    throw new InvalidDataException($"Investigation fact '{id}' requires '{prerequisite}'.");
    }

    private static bool IsStoryMinute(int minute) => minute is >= 0 and < MinutesPerDay;
}
