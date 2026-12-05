using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Watcher.Domain.Investigation;
using Watcher.Domain.Keeper;

public partial class NarrativeCatalogTest : AsyncSceneTest
{
    private const int MainlineFactCount = 12;
    private const int StoryMinute = 511;

    protected override Task RunTest()
    {
        var journal = new InvestigationJournal();
        var catalog = NarrativeCatalogLoader.ReloadForTests();
        var music = NarrativeCatalogLoader.LoadMusic();
        Require(ReferenceEquals(catalog, NarrativeCatalogLoader.Load()) && ReferenceEquals(catalog, journal.Catalog),
            "The catalog cache and an existing session journal must use the registered catalog.");
        string previousLocale = TranslationServer.GetLocale();
        try
        {
            CheckLocale(UiLanguage.Chinese, catalog, music);
            CheckLocale(UiLanguage.English, catalog, music);
        }
        finally
        {
            TranslationServer.SetLocale(previousLocale);
        }
        CheckJournal(journal, catalog);
        GD.Print("Narrative catalogs passed bilingual assets, remark rotation, and the twelve-fact journal round trip.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckLocale(UiLanguage language, NarrativeCatalog catalog, MusicCatalog music)
    {
        UiText.ApplyLanguage(language);
        NarrativeCatalogLoader.ValidateRuntimeAssets(catalog, music);
        foreach (var kind in Enum.GetValues<PlayerRemarkKind>()) CheckRemarkRotation(catalog, kind);
    }

    private static void CheckRemarkRotation(NarrativeCatalog catalog, PlayerRemarkKind kind)
    {
        var group = catalog.RequireRemarkGroup(kind.ToString());
        var remarks = new PlayerRemarks(catalog);
        PlayerRemark? emitted = null;
        remarks.Emitted += remark => emitted = remark;

        void CheckLine(RemarkLineDefinition line, TensionReading tension = default)
        {
            emitted = null;
            Require(remarks.TryEmit(kind, tension) && emitted == new PlayerRemark(kind, line.Id, line.TextKey, line.TransmissionId),
                $"Expected '{line.Id}' from '{kind}'.");
            Require(!string.IsNullOrWhiteSpace(UiText.Subtitle(line.TextKey)), $"Subtitle '{line.TextKey}' is blank.");
            double halfCooldown = group.CooldownSeconds / 2d;
            remarks.Advance(halfCooldown);
            Require(!remarks.TryEmit(kind, tension), $"'{kind}' emitted before its cooldown elapsed.");
            remarks.Advance(halfCooldown);
        }

        foreach (var line in group.CalmLines) CheckLine(line);
        CheckLine(group.CalmLines[0]);
        if (group.InjuredLine is { } injured) CheckLine(injured, new(1f, TensionSource.Injury));
        if (group.StoryUrgentLine is { } urgent) CheckLine(urgent, new(1f, TensionSource.Story));
    }

    private static void CheckJournal(InvestigationJournal journal, NarrativeCatalog catalog)
    {
        Require(catalog.Facts.Count == MainlineFactCount, $"Expected {MainlineFactCount} mainline facts.");
        var locked = catalog.Facts.Values.First(fact => !fact.Requires.IsEmpty);
        Require(!journal.ArePrerequisitesMet(locked.Id) && !journal.RecordFact(locked.Id, locked.SourceId, StoryMinute),
            $"'{locked.Id}' was available before its prerequisites.");
        RecordMainline(journal, catalog);
        CheckRestoredJournal(journal, catalog);
        CheckInvalidFacts(journal, locked.SourceId);
    }

    private static void RecordMainline(InvestigationJournal journal, NarrativeCatalog catalog)
    {
        var remaining = catalog.Facts.Values.OrderBy(fact => fact.Act).ThenBy(fact => fact.Id, StringComparer.Ordinal).ToList();
        while (remaining.Count > 0)
        {
            int ready = remaining.FindIndex(fact => journal.ArePrerequisitesMet(fact.Id));
            Require(ready >= 0, "The remaining mainline facts cannot be unlocked.");
            var fact = remaining[ready];
            Require(journal.RecordFact(fact.Id, fact.SourceId, StoryMinute), $"Could not record '{fact.Id}'.");
            remaining.RemoveAt(ready);
        }
    }

    private static void CheckRestoredJournal(InvestigationJournal journal, NarrativeCatalog catalog)
    {
        var saved = VoyageJournalState.Capture(journal) ?? throw new InvalidOperationException("The journal snapshot is missing.");
        var loaded = JsonSerializer.Deserialize<VoyageJournalState>(JsonSerializer.Serialize(saved))
            ?? throw new InvalidDataException("The journal snapshot could not be read.");
        loaded.Validate();
        var restored = new InvestigationJournal(catalog);
        restored.FactDiscovered += _ => throw new InvalidOperationException("Restoring a journal published a new discovery.");
        restored.Restore(loaded.Restore());
        Require(restored.Facts.AsSpan().SequenceEqual(journal.Facts.AsSpan()), "The restored facts changed or were reordered.");
    }

    private static void CheckInvalidFacts(InvestigationJournal journal, string mismatchedSource)
    {
        const string UnknownId = "unknown.fact";
        const string CallSignId = InvestigationJournal.StationSevenCallSignId;
        const string ReceiverSource = InvestigationJournal.WatchReceiverSource;
        RequireThrows<ArgumentException>(() => journal.RecordFact(UnknownId, ReceiverSource, StoryMinute),
            "The journal recorded an unknown fact.");
        RequireThrows<ArgumentException>(() => journal.RecordFact(CallSignId, mismatchedSource, StoryMinute),
            "The journal accepted a mismatched source.");
        RequireThrows<InvalidDataException>(() => journal.Restore([new(UnknownId, ReceiverSource, StoryMinute)]),
            "The journal restored an unknown fact.");
        RequireThrows<InvalidDataException>(() => journal.Restore([new(CallSignId, mismatchedSource, StoryMinute)]),
            "The journal restored a fact from the wrong source.");
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
