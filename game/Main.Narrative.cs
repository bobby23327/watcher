using Godot;
using System;
using System.Collections.Immutable;
using System.Globalization;
using Watcher.Domain.Investigation;

public partial class Main
{
    private const string StartupScenePath = "res://game/startup.tscn";
    private ImmutableArray<InvestigationFact> _logbookFacts;
    private string _logbookLocale;

    private void BindStationReceiver()
    {
        NarrativeCatalogLoader.Load();
        _receiver = new() { Name = "StationReceiver" };
        AddChild(_receiver);
        _receiver.Bind(Station, Player, _investigation);
        _receiver.CaptionChanged += OnReceiverCaption;
        _receiver.ListeningChanged += OnListeningChanged;
        _receiver.SignalIntegrityChanged += OnReceiverSignalIntegrity;
        _investigation.FactDiscovered += OnDiscovered;
        var button = GetNode<Button>("%Logbook");
        button.Show();
        button.Pressed += ShowLogbook;
    }

    private void PrepareEvacuation(VoyageOpeningPlan.Departure departure)
    {
        _evacuation = new EvacuationDirector { Name = "EvacuationDirector" };
        AddChild(_evacuation);
        _evacuation.Bind(Station, Player, _voyage, _investigation, freshRun: departure.OpeningSnapshot != null);
        _evacuation.Radio.CaptionChanged += OnEvacuationRadioCaption;
        _evacuation.Radio.SignalIntegrityChanged += OnEvacuationSignalIntegrity;
        _evacuation.DialogueBusyChanged += OnEvacuationDialogueBusyChanged;
        _evacuation.SideNoticeRequested += _presentation.Story.QueueSideNotice;
        _evacuation.SetHintDevice(_presentation.HintDevice);
        _evacuation.ObjectiveUpdated += OnEvacuationObjectiveUpdated;
        _evacuation.ObjectiveRestored += OnEvacuationObjectiveRestored;
        _evacuation.ObjectiveClearRequested += OnEvacuationObjectiveClearRequested;
        _evacuation.ObjectivePulseRequested += OnEvacuationObjectivePulseRequested;
        _evacuation.EpilogueTriggered += OnEvacuationEpilogue;
        if (departure.OpeningSnapshot == null)
            _presentation.Objectives.SetObjectiveImmediate(_evacuation.BuildCurrentObjectiveView());
        SyncDialogueBusy();
        _epilogue = new ShiftEpilogueOverlay { Name = "ShiftEpilogue" };
        _presentation.AddChild(_epilogue);
        _epilogue.OpenLogbookRequested += OnEpilogueOpenLogbook;
        _epilogue.FreeRoamRequested += OnEpilogueFreeRoam;
        _epilogue.RestartShiftRequested += OnEpilogueRestartShift;
    }

    private void ReleaseStationReceiver()
    {
        if (_receiver == null) return;
        _receiver.CaptionChanged -= OnReceiverCaption;
        _receiver.ListeningChanged -= OnListeningChanged;
        _receiver.SignalIntegrityChanged -= OnReceiverSignalIntegrity;
        _investigation.FactDiscovered -= OnDiscovered;
        if (_logbook != null) _logbook.BackRequested -= CloseLogbookPage;
    }

    private void ReleaseEvacuation()
    {
        if (_evacuation != null)
        {
            if (IsInstanceValid(_evacuation.Radio))
            {
                _evacuation.Radio.CaptionChanged -= OnEvacuationRadioCaption;
                _evacuation.Radio.SignalIntegrityChanged -= OnEvacuationSignalIntegrity;
            }
            _evacuation.DialogueBusyChanged -= OnEvacuationDialogueBusyChanged;
            _evacuation.SideNoticeRequested -= _presentation.Story.QueueSideNotice;
            _evacuation.ObjectiveUpdated -= OnEvacuationObjectiveUpdated;
            _evacuation.ObjectiveRestored -= OnEvacuationObjectiveRestored;
            _evacuation.ObjectiveClearRequested -= OnEvacuationObjectiveClearRequested;
            _evacuation.ObjectivePulseRequested -= OnEvacuationObjectivePulseRequested;
            _evacuation.EpilogueTriggered -= OnEvacuationEpilogue;
            if (IsInstanceValid(_presentation)) _presentation.Objectives?.ResetImmediate();
            _evacuation = null;
            SyncDialogueBusy();
        }
        if (_epilogue != null)
        {
            _epilogue.OpenLogbookRequested -= OnEpilogueOpenLogbook;
            _epilogue.FreeRoamRequested -= OnEpilogueFreeRoam;
            _epilogue.RestartShiftRequested -= OnEpilogueRestartShift;
            _epilogue = null;
        }
    }

    private bool IsAnyRadioActive() => (_receiver?.IsListening ?? false) || (_evacuation?.IsDialogueBusy ?? false);

    private bool IsAnyDialogueActive() => IsAnyRadioActive() || (_environmentCaptions?.HasActiveDialogue ?? false);

    private void SyncDialogueBusy()
    {
        if (!IsInstanceValid(_presentation) || !IsInstanceValid(_presentation.Story)) return;
        _presentation.Story.SetDialogueBusy(IsAnyDialogueActive());
    }

    private void OnReceiverCaption(StationRadioCaption? caption)
    {
        RefreshActiveRadioCaption();
        SyncDialogueBusy();
    }

    private void OnEvacuationRadioCaption(StationRadioCaption? caption)
    {
        RefreshActiveRadioCaption();
        SyncEnvironmentCaptions();
        SyncDialogueBusy();
    }

    private void OnEvacuationDialogueBusyChanged(bool busy)
    {
        SyncEnvironmentCaptions();
        SyncDialogueBusy();
    }

    private void OnEvacuationObjectiveUpdated(ObjectiveView view, bool completePrevious)
    {
        if (_evacuation.SuppressesFixedReceiver) _receiver?.CancelListening();
        _presentation.Objectives.ShowObjective(view, completePrevious);
    }

    private void OnEvacuationObjectiveRestored(ObjectiveView? view) =>
        _presentation.Objectives.SetObjectiveImmediate(view);

    private void OnEvacuationObjectiveClearRequested() =>
        _presentation.Objectives.CompleteAndClear();

    private void OnEvacuationObjectivePulseRequested() =>
        _presentation.Objectives.PulseCurrent();

    private void OnHintDeviceChanged(BindingDevice device)
    {
        _evacuation?.SetHintDevice(device);
        RefreshActiveObjectiveText();
    }

    private void RefreshActiveObjectiveText()
    {
        if (_evacuation == null || !IsInstanceValid(_presentation)) return;
        var current = _evacuation.BuildCurrentObjectiveView();
        if (current is { } currentView) _presentation.Objectives.RefreshText(currentView);
        string shownId = _presentation.Objectives.CurrentObjectiveId;
        if (!string.IsNullOrEmpty(shownId) && shownId != current?.Id &&
            _evacuation.BuildObjectiveViewById(shownId) is { } shownView)
            _presentation.Objectives.RefreshText(shownView);
    }

    private void OnEnvironmentDialogueActiveChanged(bool active) => SyncDialogueBusy();

    private void OnReceiverSignalIntegrity(float integrity)
    {
        if (_receiver?.IsListening == true) _presentation.Story.SetSignalIntegrity(integrity);
    }

    private void OnEvacuationSignalIntegrity(float integrity)
    {
        if (_receiver?.IsListening != true && _evacuation?.Radio.IsPlaying == true)
            _presentation.Story.SetSignalIntegrity(integrity);
    }

    private void RefreshActiveRadioCaption()
    {
        if (_receiver is { IsListening: true } receiver)
        {
            if (receiver.Caption is { } cue)
                _presentation.Story.SetCaption(UiText.Label(cue.SpeakerKey), UiText.Subtitle(cue.TranslationKey), receiver.SignalIntegrity);
            else
                _presentation.Story.ClearCaption();
        }
        else if (_evacuation?.Radio is { IsPlaying: true, Caption: { } evacCue } radio)
            _presentation.Story.SetCaption(UiText.Label(evacCue.SpeakerKey), UiText.Subtitle(evacCue.TranslationKey), radio.SignalIntegrity);
        else
            _presentation.Story.ClearCaption();
    }

    private void OnListeningChanged(bool listening)
    {
        _evacuation?.Radio.SetReceiverListening(listening);
        RefreshActiveRadioCaption();
        SyncEnvironmentCaptions();
        SyncDialogueBusy();
    }

    private void SyncEnvironmentCaptions() => _environmentCaptions.SetPresenting(!IsAnyRadioActive() &&
        _session == Session.Patrol && !HasDebugControl && !_mouseCaptureSuspended);

    private void OnDiscovered(InvestigationFactDiscovered occurrence)
    {
        var fact = occurrence.Fact;
        var entry = NarrativeCatalogLoader.Load().RequireFact(fact.Id);
        string text = string.Format(CultureInfo.InvariantCulture, UiText.Label("UI_FACT_NOTE"),
            FormatTime(fact.StoryMinuteOfDay), UiText.Label(entry.TitleKey));
        _presentation.Story.QueueNote(text);
    }

    private void OnEvacuationEpilogue(TimeSpan elapsed, int loggedFacts, int totalFacts)
    {
        SetSession(Session.Epilogue);
        _epilogue.BeginBlackoutSequence(elapsed, loggedFacts, totalFacts, _presentation.InkTheme, silenceSeconds: 5.5);
    }

    private void OnEpilogueOpenLogbook()
    {
        _epilogue.HideForLogbook();
        _logbookReturnsToEpilogue = true;
        ShowLogbook();
    }

    private void OnEpilogueFreeRoam()
    {
        _logbookReturnsToEpilogue = false;
        _epilogue.ResetToHidden();
        _evacuation?.EnterFreeRoam();
        SetSession(Session.Patrol);
    }

    private void OnEpilogueRestartShift() => RestartShift();

    private void RestartShift()
    {
        _logbookReturnsToEpilogue = false;
        _voyage?.ClearSavedFiles();
        var error = GetTree().ChangeSceneToFile(StartupScenePath);
        if (error != Error.Ok)
            throw new InvalidOperationException($"Cannot restart shift via {StartupScenePath} ({error}).");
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
        _logbook.CloseBook(immediate: _logbookReturnsToEpilogue);
        if (_logbookReturnsToEpilogue && _epilogue != null)
        {
            _logbookReturnsToEpilogue = false;
            SetSession(Session.Epilogue);
            _epilogue.ReturnFromLogbook();
            return;
        }
        SetSession(Session.PauseMenu);
    }
}
