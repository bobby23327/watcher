using Godot;
using System;
using System.Globalization;
using Watcher.Domain.Investigation;

public partial class Main
{
    private readonly record struct LogEntryDefinition(StringName Title, StringName Source, StringName Body, string ArtPath);
    private static readonly System.Collections.Generic.Dictionary<string, LogEntryDefinition> LogEntries = new()
    {
        [InvestigationJournal.StationSevenCallSignId] = new("UI_STATION_SEVEN_FACT_TITLE", "UI_STATION_SEVEN",
            "UI_STATION_SEVEN_FACT_BODY", "res://game/ui/story/station_no_7.webp"),
    };
    private void BindStationReceiver()
    {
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
        else _presentation.Story.SetCaption(UiText.Label("UI_STATION_SEVEN"), UiText.Subtitle(cue.TranslationKey), _receiver.SignalIntegrity);
    }

    private void OnListeningChanged(bool listening) => _environmentCaptions.SetPresenting(!listening &&
        _session == Session.Patrol && !HasDebugControl && !_mouseCaptureSuspended);

    private void OnDiscovered(InvestigationFactDiscovered occurrence)
    {
        var fact = occurrence.Fact;
        string text = string.Format(CultureInfo.InvariantCulture, UiText.Label("UI_FACT_NOTE"),
            FormatTime(fact.StoryMinuteOfDay), UiText.Label(LogEntries[fact.Id].Title));
        _presentation.Story.QueueNote(text);
    }

    private void ShowLogbook()
    {
        var facts = _investigation.Facts;
        var entries = new UiLogEntry[facts.Length];
        for (int i = 0; i < entries.Length; i++) entries[i] = PresentFact(facts[facts.Length - i - 1]);
        EnsureLogbook();
        SetSession(Session.Logbook);
        _logbook.Open(entries, _presentation.InkTheme);
    }

    private void EnsureLogbook()
    {
        if (_logbook != null) return;
        _logbook = new() { Name = "WatchLogbook" };
        _logbook.BackRequested += CloseLogbookPage;
        _presentation.AddChild(_logbook);
    }

    internal static UiLogEntry PresentFact(InvestigationFact fact)
    {
        var entry = LogEntries[fact.Id];
        return new(fact.Id, UiText.Label(entry.Title), UiText.Label(entry.Source), FormatTime(fact.StoryMinuteOfDay),
            UiText.Label(entry.Body), SeaInkAssets.Load<Texture2D>(entry.ArtPath));
    }

    private static string FormatTime(int minuteOfDay) =>
        new TimeOnly(minuteOfDay / 60, minuteOfDay % 60).ToString("HH:mm", CultureInfo.InvariantCulture);

    private void CloseLogbookPage()
    {
        if (_logbook.GoBack()) return;
        _logbook.Hide();
        SetSession(Session.PauseMenu);
    }
}
