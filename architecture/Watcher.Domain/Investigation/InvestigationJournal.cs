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

    public ImmutableArray<InvestigationFact> Facts { get; private set; } = [];
    public event Action<InvestigationFactDiscovered>? FactDiscovered;

    public bool Contains(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var fact in Facts)
            if (fact.Id == id) return true;
        return false;
    }

    public bool RecordStationSeven(int storyMinuteOfDay)
    {
        if (!IsStoryMinute(storyMinuteOfDay))
            throw new ArgumentOutOfRangeException(nameof(storyMinuteOfDay));
        if (Contains(StationSevenCallSignId)) return false;
        var fact = new InvestigationFact(StationSevenCallSignId, WatchReceiverSource, storyMinuteOfDay);
        Facts = Facts.Add(fact);
        FactDiscovered?.Invoke(new(fact));
        return true;
    }

    public void Restore(ImmutableArray<InvestigationFact> facts)
    {
        ValidateSnapshot(facts);
        Facts = facts;
    }

    public static void ValidateSnapshot(ImmutableArray<InvestigationFact> facts)
    {
        if (facts.IsDefault) throw new InvalidDataException("Investigation facts must be initialized.");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in facts)
        {
            if (fact is not { Id: StationSevenCallSignId, Source: WatchReceiverSource })
                throw new InvalidDataException("Unknown investigation fact or source.");
            if (!IsStoryMinute(fact.StoryMinuteOfDay))
                throw new InvalidDataException("An investigation fact needs a valid story minute.");
            if (!identities.Add(fact.Id))
                throw new InvalidDataException($"Duplicate investigation fact '{fact.Id}'.");
        }
    }

    private static bool IsStoryMinute(int minute) => minute is >= 0 and < MinutesPerDay;
}
