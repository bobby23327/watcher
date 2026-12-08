#nullable enable
using System;
using System.Collections.Immutable;
using System.IO;
using System.Text.Json.Serialization;
using Watcher.Domain.Investigation;

public readonly record struct VoyageJournalFact(
    [property: JsonRequired] string Id,
    [property: JsonRequired] string Source,
    [property: JsonRequired] int StoryMinuteOfDay)
{
    internal static VoyageJournalFact Capture(InvestigationFact fact) => new(fact.Id, fact.Source, fact.StoryMinuteOfDay);
    internal InvestigationFact Restore() => new(Id, Source, StoryMinuteOfDay);
}

public sealed record VoyageJournalState([property: JsonRequired] ImmutableArray<VoyageJournalFact> Facts)
{
    internal static VoyageJournalState? Capture(InvestigationJournal journal) => journal.Facts.IsEmpty
        ? null : new(ImmutableArray.CreateRange(journal.Facts, VoyageJournalFact.Capture));

    internal ImmutableArray<InvestigationFact> Restore() => ImmutableArray.CreateRange(Facts, fact => fact.Restore());

    internal void Validate()
    {
        if (Facts.IsDefaultOrEmpty)
            throw new InvalidDataException("A persisted investigation journal requires facts.");
        InvestigationJournal.ValidateSnapshot(Restore(), enforcePrerequisites: true);
    }

    public bool Equals(VoyageJournalState? other) => other != null && Facts.AsSpan().SequenceEqual(other.Facts.AsSpan());

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var fact in Facts.AsSpan()) hash.Add(fact);
        return hash.ToHashCode();
    }
}
