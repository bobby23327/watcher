using Godot;
using System;
using System.Collections.Immutable;
using System.Globalization;
using Watcher.Domain.Investigation;

public partial class Main
{
    private ImmutableArray<InvestigationFact> _logbookFacts;
    private string _logbookLocale;

    private void BindStationReceiver()
    {
        NarrativeCatalogLoader.Load();
        _receiver = new() { Name = "StationReceiver" };
        AddChild(_receiver);
        _receiver.Bind(Station, Player, _investigation);
        _receiver.CaptionChanged += OnRadioCaption;
        _receiver.ListeningChanged += OnListeningChanged;
        _receiver.SignalIntegrityChanged += _presentation.Story.SetSignalIntegrity;
        _investigation.FactDiscovered += OnDiscovered;
        var button = GetNode<Button>("%Logbook");
        button.Show();
        button.Pressed += ShowLogbook;
    }

    private void ReleaseStationReceiver()
    {
        if (_receiver == null) return;
        _receiver.CaptionChanged -= OnRadioCaption;
        _receiver.ListeningChanged -= OnListeningChanged;
        _receiver.SignalIntegrityChanged -= _presentation.Story.SetSignalIntegrity;
        _investigation.FactDiscovered -= OnDiscovered;
        if (_logbook != null) _logbook.BackRequested -= CloseLogbookPage;
    }

    private void OnRadioCaption(StationRadioCaption? caption)
    {
        if (caption is not { } cue) _presentation.Story.ClearCaption();
        else _presentation.Story.SetCaption(UiText.Label(cue.SpeakerKey), UiText.Subtitle(cue.TranslationKey), _receiver.SignalIntegrity);
    }

    private void OnListeningChanged(bool listening) => _environmentCaptions.SetPresenting(!listening &&
        _session == Session.Patrol && !HasDebugControl && !_mouseCaptureSuspended);

    private void OnDiscovered(InvestigationFactDiscovered occurrence)
    {
        var fact = occurrence.Fact;
        var entry = NarrativeCatalogLoader.Load().RequireFact(fact.Id);
        string text = string.Format(CultureInfo.InvariantCulture, UiText.Label("UI_FACT_NOTE"),
            FormatTime(fact.StoryMinuteOfDay), UiText.Label(entry.TitleKey));
        _presentation.Story.QueueNote(text);
    }

    private void ShowLogbook()
    {
        EnsureLogbook();
        RefreshLogbookEntries();
        SetSession(Session.Logbook);
        _logbook.Open(_presentation.InkTheme);
    }

    private void RefreshLogbookEntries()
    {
        var facts = _investigation.Facts;
        string locale = TranslationServer.GetLocale();
        if (_logbookFacts == facts && _logbookLocale == locale) return;
        var entries = new UiLogEntry[facts.Length];
        for (int i = 0; i < entries.Length; i++) entries[i] = PresentFact(facts[facts.Length - i - 1]);
        _logbook.SetEntries(entries);
        (_logbookFacts, _logbookLocale) = (facts, locale);
    }

    private void EnsureLogbook()
    {
        if (_logbook != null) return;
        _logbook = new() { Name = "WatchLogbook" };
        _logbook.BackRequested += CloseLogbookPage;
        _presentation.AddChild(_logbook);
        _logbook.ApplyAppearance(_settings.PresentationPreferences);
        _logbook.SetQuality(_settings.CurrentInkQuality);
        _logbook.SetWind(_presentation.CurrentWind, _presentation.CurrentGale);
    }

    internal static UiLogEntry PresentFact(InvestigationFact fact)
    {
        var entry = NarrativeCatalogLoader.Load().RequireFact(fact.Id);
        return new(fact.Id, UiText.Label(entry.TitleKey), UiText.Label(entry.SourceKey), FormatTime(fact.StoryMinuteOfDay),
            UiText.Label(entry.BodyKey), SeaInkAssets.Load<Texture2D>(entry.ArtPath));
    }

    private static string FormatTime(int minuteOfDay) =>
        new TimeOnly(minuteOfDay / 60, minuteOfDay % 60).ToString("HH:mm", CultureInfo.InvariantCulture);

    private void CloseLogbookPage()
    {
        if (_logbook.GoBack()) return;
        _logbook.CloseBook();
        SetSession(Session.PauseMenu);
    }
}
