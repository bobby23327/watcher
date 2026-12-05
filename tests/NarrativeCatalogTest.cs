#nullable enable
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Watcher.Domain.Investigation;
using Watcher.Domain.Keeper;

public partial class NarrativeCatalogTest : AsyncSceneTest
{
    private const int MainlineFactCount = 6;
    private const int StoryMinute = 511;
    private const string PlannedCall = "tx.keeper.boundary_calm";
    private const string QueuedCall = "tx.keeper.dead_calm";

    protected override async Task RunTest()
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
        await CheckStoryRadio(catalog);
        GD.Print($"Narrative catalogs passed bilingual assets, remark rotation, the {MainlineFactCount}-fact journal round trip, and story radio.");
        Quit();
    }

    private async Task CheckStoryRadio(NarrativeCatalog catalog)
    {
        var mix = new ImmersionAudio();
        foreach (string name in new[] { "WaterBed", "Plunge", "Surface" })
            mix.AddChild(new AudioStreamPlayer { Name = name });
        mix.AddChild(new Camera3D { Current = true });
        var radio = new StoryRadioChannel();
        mix.AddChild(radio);
        Root.AddChild(mix);
        radio.Bind(mix, catalog, () => "zh-CN");

        var carrier = radio.GetNode<AudioStreamPlayer>("LocalCarrier");
        CheckPlannedCalls(radio, catalog, carrier);
        await CheckRecordedCall(radio, mix);
        radio.Play(PlannedCall);
        mix.RemoveChild(radio);
        Require(!radio.IsPlaying && radio.Caption == null && radio.SignalIntegrity == 0f && !carrier.Playing,
            "Story radio kept an active call after leaving the tree.");
        await ToSignal(this, SignalName.ProcessFrame);
        Require(radio.GetChildCount() == 0, "Story radio kept its audio players after leaving the tree.");
        radio.Free();
        mix.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void CheckPlannedCalls(StoryRadioChannel radio, NarrativeCatalog catalog, AudioStreamPlayer carrier)
    {
        var first = catalog.RequireTransmission(PlannedCall).ResolveVoice("zh-CN", catalog.DefaultVoiceLocale);
        var second = catalog.RequireTransmission(QueuedCall).ResolveVoice("zh-CN", catalog.DefaultVoiceLocale);
        var completed = new List<string>();
        radio.Finished += completed.Add;
        radio.Play(PlannedCall);
        radio.Play(QueuedCall, interrupt: false);
        radio._Process(first.Cues[0].StartSeconds + 0.01);
        Require(carrier.Playing && radio.Caption?.TranslationKey == first.Cues[0].TextKey,
            "A planned call did not start static and present its cue.");
        float clear = radio.SignalIntegrity;
        radio.SetPowerSag(0.7f);
        float sagged = radio.SignalIntegrity;
        radio.SetInterference(0.8f);
        Require(radio.SignalIntegrity < sagged && sagged < clear, "Both signal losses must affect integrity.");
        radio.SetPaused(true);
        radio._Process(first.Cues[^1].EndSeconds);
        Require(completed.Count == 0 && carrier.StreamPaused && radio.Caption?.TranslationKey == first.Cues[0].TextKey,
            "Pausing a planned call must suspend static and the cue clock.");
        radio.SetPaused(false);
        radio._Process(first.Cues[^1].EndSeconds);
        radio._Process(second.Cues[0].StartSeconds + 0.01);
        Require(completed.SequenceEqual(new[] { PlannedCall }) && radio.Caption?.TranslationKey == second.Cues[0].TextKey,
            "Completing a planned call must advance to the queued call.");
        radio.Play(PlannedCall);
        radio._Process(first.Cues[0].StartSeconds + 0.01);
        Require(radio.Caption?.TranslationKey == first.Cues[0].TextKey && completed.Count == 1,
            "Interrupting a call must replace its cue without reporting a completion.");
        radio.Stop();
        radio.Finished -= completed.Add;
    }

    private async Task CheckRecordedCall(StoryRadioChannel radio, ImmersionAudio mix)
    {
        var output = radio.GetNode<StationRadioOutput>("StationRadioOutput");
        var position = new Vector3(1f, 0f, -1f);
        string? completed = null;
        bool heardCaption = false;
        radio.Finished += OnFinished;
        radio.CaptionChanged += OnCaption;
        radio.Play(StationRadio.DefaultTransmissionId, position);
        Require(output.GlobalPosition.IsEqualApprox(position) && output.Speech.Bus == mix.RadioBus &&
            output.Carrier.Bus == mix.RadioBus && output.Speech.Stream is AudioStreamWav,
            "A recorded world call must route its WAV and carrier through the spatial radio mix.");
        ulong deadline = Time.GetTicksMsec() + 9000;
        while (radio.IsPlaying)
        {
            Require(Time.GetTicksMsec() < deadline, "Story radio did not finish its recorded call.");
            await ToSignal(CreateTimer(0.02), SceneTreeTimer.SignalName.Timeout);
        }
        Require(heardCaption && completed == StationRadio.DefaultTransmissionId && radio.Caption == null && !output.Carrier.Playing,
            "A recorded call did not present its cue and stop its carrier on completion.");
        radio.Finished -= OnFinished;
        radio.CaptionChanged -= OnCaption;

        void OnFinished(string id) => completed = id;
        void OnCaption(StationRadioCaption? caption) => heardCaption |= caption?.TranslationKey == "RADIO_STATION_07_RADIO_CHECK";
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
