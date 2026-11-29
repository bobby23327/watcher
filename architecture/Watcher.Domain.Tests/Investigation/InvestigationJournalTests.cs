using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Investigation;

namespace Watcher.Domain.Tests.Investigation;

[TestClass]
public sealed class InvestigationJournalTests
{
    private static readonly InvestigationFact StationSeven = new(
        InvestigationJournal.StationSevenCallSignId, InvestigationJournal.WatchReceiverSource, 1364);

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
}
