#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Investigation;

namespace Watcher.Domain.Tests.Investigation;

[TestClass]
public sealed class InvestigationJournalTests
{
    private static readonly InvestigationFact StationSeven = new(
        InvestigationJournal.StationSevenCallSignId, InvestigationJournal.WatchReceiverSource, 1364);
    private static readonly InvestigationFact TideCave = new("watch.tide-cave.tape", "watch-04.tide-cave-case", 511);
    private static readonly InvestigationFact Echo = new("platform.echo-intercept", "platform-01.radio-pocket", 620);
    private static readonly InvestigationFact Archive = new("offshore.archive", "archive.recorder", 848);

    [TestMethod]
    public void ConfirmingPublishesOneDiscoveryAndKeepsTheFirstStoryMinute()
    {
        var journal = new InvestigationJournal();
        InvestigationFactDiscovered? discovered = null;
        journal.FactDiscovered += discovery =>
        {
            Assert.IsNull(discovered);
            Assert.AreEqual(discovery.Fact, journal.Facts.Single());
            discovered = discovery;
        };

        Assert.IsTrue(journal.RecordStationSeven(StationSeven.StoryMinuteOfDay));
        Assert.IsFalse(journal.RecordStationSeven(0));
        Assert.AreEqual(StationSeven, journal.Facts.Single());
        Assert.AreEqual(new InvestigationFactDiscovered(StationSeven), discovered);
    }

    [TestMethod]
    public void RestoringDoesNotRevealTheFactAgain()
    {
        var journal = new InvestigationJournal();
        journal.FactDiscovered += _ => Assert.Fail("A save restore must not publish discoveries.");

        journal.Restore([StationSeven]);
        Assert.AreEqual(StationSeven, journal.Facts.Single());
        Assert.IsFalse(journal.RecordStationSeven(0));
        journal.Restore([]);
        Assert.AreEqual(0, journal.Facts.Length);
    }

    [DataTestMethod]
    [DataRow(-1)]
    [DataRow(1440)]
    public void AStoryMinuteMustFallWithinTheStoryDay(int minute)
    {
        var journal = new InvestigationJournal();
        Assert.ThrowsException<System.ArgumentOutOfRangeException>(() => journal.RecordStationSeven(minute));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([StationSeven with { StoryMinuteOfDay = minute }]));
        Assert.AreEqual(0, journal.Facts.Length);
    }

    [TestMethod]
    public void InvalidIdentityOrDuplicatesCannotPartiallyRestoreTheJournal()
    {
        var journal = new InvestigationJournal();
        journal.Restore([StationSeven]);
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([StationSeven, StationSeven with { StoryMinuteOfDay = 0 }]));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([StationSeven with { Source = "other.receiver" }]));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([StationSeven with { Id = "other.callsign" }]));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore(default));
        Assert.AreEqual(StationSeven, journal.Facts.Single());
    }

    [TestMethod]
    public void DiscoveryRequiresEveryBranchOfThePrerequisiteChain()
    {
        var journal = new InvestigationJournal(CreateCatalog());
        var discoveries = new List<InvestigationFact>();
        journal.FactDiscovered += discovery => discoveries.Add(discovery.Fact);

        Assert.IsFalse(journal.RecordFact(Echo.Id, Echo.Source, Echo.StoryMinuteOfDay));
        Assert.IsFalse(journal.ArePrerequisitesMet(Archive.Id));
        Assert.IsTrue(journal.RecordStationSeven(StationSeven.StoryMinuteOfDay));
        Assert.IsTrue(journal.RecordFact(Echo.Id, Echo.Source, Echo.StoryMinuteOfDay));
        Assert.IsFalse(journal.RecordFact(Archive.Id, Archive.Source, Archive.StoryMinuteOfDay));
        Assert.IsTrue(journal.RecordFact(TideCave.Id, TideCave.Source, TideCave.StoryMinuteOfDay));
        Assert.IsTrue(journal.ArePrerequisitesMet(Archive.Id));
        Assert.IsTrue(journal.RecordFact(Archive.Id, Archive.Source, Archive.StoryMinuteOfDay));
        Assert.IsFalse(journal.RecordFact(Archive.Id, Archive.Source, 0));

        var expected = new[] { StationSeven, Echo, TideCave, Archive };
        CollectionAssert.AreEqual(expected, discoveries);
        CollectionAssert.AreEqual(expected, journal.Facts.ToArray());
    }

    [TestMethod]
    public void InvalidDiscoveryInputFailsEvenWhenTheFactHasUnmetPrerequisites()
    {
        var journal = new InvestigationJournal(CreateCatalog());
        Assert.ThrowsException<ArgumentException>(() => journal.ArePrerequisitesMet("unknown"));
        Assert.ThrowsException<ArgumentException>(() => journal.RecordFact(Echo.Id, StationSeven.Source, 1));
        Assert.ThrowsException<ArgumentException>(() => journal.RecordFact("unknown", Echo.Source, 1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => journal.RecordFact("unknown", Echo.Source, -1));
        Assert.IsTrue(journal.Facts.IsEmpty);
    }

    [TestMethod]
    public void SnapshotRestoreUsesTheInjectedCatalogAndPreservesRecordedFactsWithoutReplayingUnlocks()
    {
        var catalog = CreateCatalog();
        var journal = new InvestigationJournal(catalog);
        journal.FactDiscovered += _ => Assert.Fail("Restoring a snapshot must not publish discoveries.");
        InvestigationJournal.ValidateSnapshot([Archive, StationSeven], catalog);
        journal.Restore([Archive, StationSeven]);
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([Echo with { Source = Archive.Source }]));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([Echo, Echo with { StoryMinuteOfDay = 1 }]));
        Assert.ThrowsException<InvalidDataException>(() => journal.Restore([Echo with { Id = null! }]));
        Assert.ThrowsException<InvalidDataException>(() => InvestigationJournal.ValidateSnapshot([Archive], NarrativeCatalog.Default));
        CollectionAssert.AreEqual(new[] { Archive, StationSeven }, journal.Facts.ToArray());
    }

    [TestMethod]
    public void StrictSnapshotRequiresTheWholeEvacuationFactChain()
    {
        InvestigationFact tower = new("evac.tower-awake", "watch-04.evac-wake", 900);
        InvestigationFact legacy = new("evac.core-legacy", "legacy.relay-core", 920);
        InvestigationFact kittiwake = new("evac.core-kittiwake", "kittiwake.relay-core", 950);
        InvestigationFact spit = new("evac.core-spit", "spit.relay-core", 965);
        InvestigationFact warning = new("evac.warning-sent", "watch-04.telegraph", 990);
        var catalog = CatalogFromFacts([
            Definition(tower), Definition(legacy, tower.Id), Definition(kittiwake, tower.Id), Definition(spit, tower.Id),
            Definition(warning, legacy.Id, kittiwake.Id, spit.Id),
        ]);

        InvestigationJournal.ValidateSnapshot([warning], catalog);
        Assert.ThrowsException<InvalidDataException>(() =>
            InvestigationJournal.ValidateSnapshot([warning], catalog, enforcePrerequisites: true));
        Assert.ThrowsException<InvalidDataException>(() =>
            InvestigationJournal.ValidateSnapshot([legacy, kittiwake, spit, warning], catalog, enforcePrerequisites: true));
        InvestigationJournal.ValidateSnapshot([tower, legacy, kittiwake, spit, warning], catalog, enforcePrerequisites: true);
    }

    [TestMethod]
    [DoNotParallelize]
    public void RegisteringAnActiveCatalogUpdatesDefaultJournalsAndStaticSnapshotValidation()
    {
        var previous = InvestigationJournal.ActiveCatalog;
        var existing = new InvestigationJournal();
        var explicitlyConfigured = new InvestigationJournal(previous);
        var catalog = CreateCatalog();
        try
        {
            InvestigationJournal.RegisterActiveCatalog(catalog);
            Assert.AreSame(catalog, new InvestigationJournal().Catalog);
            Assert.AreSame(catalog, existing.Catalog);
            Assert.AreSame(previous, explicitlyConfigured.Catalog);
            InvestigationJournal.ValidateSnapshot([Echo]);
            Assert.IsTrue(existing.RecordStationSeven(StationSeven.StoryMinuteOfDay));
            Assert.IsTrue(existing.RecordFact(Echo.Id, Echo.Source, Echo.StoryMinuteOfDay));
            Assert.ThrowsException<ArgumentNullException>(() => InvestigationJournal.RegisterActiveCatalog(null!));
            Assert.AreSame(catalog, InvestigationJournal.ActiveCatalog);
        }
        finally
        {
            InvestigationJournal.RegisterActiveCatalog(previous);
        }
    }

    private static NarrativeCatalog CreateCatalog()
    {
        FactDefinition[] facts =
        [
            NarrativeCatalog.Default.RequireFact(StationSeven.Id),
            Definition(TideCave, StationSeven.Id),
            Definition(Echo, StationSeven.Id),
            Definition(Archive, TideCave.Id, Echo.Id),
        ];
        return CatalogFromFacts(facts);
    }

    private static NarrativeCatalog CatalogFromFacts(FactDefinition[] facts) =>
        NarrativeCatalog.FromJson(JsonSerializer.Serialize(new { schemaVersion = 1, facts }),
            """{ "schemaVersion": 1, "defaultVoiceLocale": "en", "transmissions": [], "remarkGroups": [] }""");

    private static FactDefinition Definition(InvestigationFact fact, params string[] requires) =>
        new(fact.Id, 1, fact.Source, "watch_station", "TITLE", "SOURCE", "BODY", "res://art.webp", [.. requires]);
}
