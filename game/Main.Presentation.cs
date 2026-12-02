using Godot;
using System;
using Watcher.Domain.Investigation;

public partial class Main
{
    private UiPresentationHub _presentation;
    private AcousticCaptions _environmentCaptions;
    private PauseFrameCapture _pauseCapture;
    private PauseFrame _pauseFrame;
    private bool _capturingOverlay;
    private readonly Viewport3DSuspension _pauseDraw = new();
    private PatrolStorm _stormPresentation;
    private StationReceiverInteraction _receiver;
    private WatchLogbook _logbook;
    private readonly InvestigationJournal _investigation = new();

    private void BindPresentation()
    {
        UiText.ApplyLanguage(_settings.PresentationPreferences.Language);
        _presentation = new() { Name = "PatrolPresentation" };
        AddChild(_presentation);
        _environmentCaptions = new() { Name = "AudioCaptions" };
        AddChild(_environmentCaptions);
        _environmentCaptions.UseSeaInk(_presentation.InkTheme, SeaInkAssets.Ink);
        Station.Audio.AttachCaptions(_environmentCaptions);
        BindPresentationInputs();
        StylePauseMenu();
        UiText.LanguageChanged += RefreshPresentationLanguage;
        if (DisplayServer.GetName() != "headless") _pauseCapture = new();
        if (EnableVoyage) BindStationReceiver();
    }

    private void BindPresentationInputs()
    {
        _settings.UseSessionBackdrop();
        _settings.ApplySeaInkTheme(_presentation.InkTheme, SeaInkAssets.PreviewAperture, SeaInkAssets.Brass);
        Player.InteractionFocusChanged += _presentation.ChangeFocus;
        _settings.PresentationPreferencesChanged += ApplyInterfacePreferences;
        ApplyInterfacePreferences(_settings.PresentationPreferences);
        _settings.ControlPreferencesChanged += ApplyControlPreferences;
        ApplyControlPreferences(_settings.ControlPreferences);
        _stormPresentation = GetNode<PatrolStorm>("Storm");
        _stormPresentation.InterfaceWindSampled += _presentation.SetWind;
        Station.FixtureVoltageSagChanged += OnInterfaceVoltageSag;
    }

    private void StylePauseMenu()
    {
        var menu = _breakPanel.GetNode<Control>("Menu");
        _presentation.StyleMenu(menu);
        _confirmRecovery.Theme = _presentation.InkTheme;
        RefreshPresentationLanguage();
    }

    private void RefreshPresentationLanguage()
    {
        _confirmRecovery.Title = UiText.Label("UI_RECOVERY");
        _confirmRecovery.DialogText = UiText.Label("UI_RECOVERY_EXPLAIN");
        _confirmRecovery.OkButtonText = UiText.Label("UI_CONFIRM_RETURN");
        _confirmRecovery.CancelButtonText = UiText.Label("UI_CANCEL");
        GetNode<Label>("%PauseTitle").Text = UiText.Label("UI_PAUSED");
        foreach (var (button, key) in new[] { ("%Resume", "UI_RESUME"), ("%Settings", "UI_SETTINGS"),
            ("%SaveAndExit", "UI_SAVE_AND_EXIT"), ("%RecoverVoyage", "UI_RECOVERY"), ("%Tools", "UI_DEBUG"),
            ("%Logbook", "UI_LOGBOOK") })
            GetNode<Button>(button).Text = UiText.Label(key);
        var observation = GetNode<ObservationPoint>("SettingsView");
        observation.Title = UiText.Label("UI_SETTINGS_PREVIEW_SITE");
        _settings.GetNode<Label>("%PreviewTitle").Text = observation.Title;
        if (_receiver != null) OnRadioCaption(_receiver.Caption);
    }

    private void ApplyInterfacePreferences(UiPreferences preferences)
    {
        _presentation.Apply(preferences);
        _environmentCaptions.ApplyAppearance(preferences);
        Player.ShowButtonHints = preferences.ShowButtonHints;
        Player.ApplyInterfaceTextSize(preferences);
        Player.ApplyCameraComfort(preferences.Camera);
        Station.Ocean.SetReducedFlashes(preferences.ReduceFlashes);
    }

    private void ApplyControlPreferences(ControlPreferences preferences) => Player.HookControlMode = preferences.HookMode;

    private void OnInterfaceVoltageSag(float sag)
    {
        _presentation.SetVoltageSag(sag);
        _receiver?.SetPowerSag(sag);
    }

    private void BeginPauseCapture()
    {
        if (_pauseCapture == null)
        {
            PresentPauseMenu(null);
            return;
        }
        _session = Session.CapturingPause;
        SetPhysicsProcess(false);
        _presentation.ClearBackdrop();
        SyncWorldPause();
        ApplyMouseMode();
        SyncPresentation();
        SuppressCaptureOverlay(true);
        _pauseCapture.Request(GetViewport(), CompletePauseCapture);
    }

    private void CompletePauseCapture(PauseFrameCapture.Result result)
    {
        switch (result)
        {
            case PauseFrameCapture.Result.Captured captured:
                PresentPauseMenu(captured.Frame);
                break;
            case PauseFrameCapture.Result.Failed failed:
                GD.PushWarning($"The pause menu is opening without a captured frame. {failed.Detail}");
                PresentPauseMenu(null);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    private void PresentPauseMenu(PauseFrame frame)
    {
        _pauseFrame = frame;
        _pauseDraw.Suspend(GetViewport());
        _submersion.SetFrozenBackdrop(true);
        _presentation.ShowBackdrop(frame);
        SuppressCaptureOverlay(false);
        ApplySession(Session.PauseMenu, Session.CapturingPause);
    }

    private void SuppressCaptureOverlay(bool suppress)
    {
        if (_capturingOverlay == suppress) return;
        _capturingOverlay = suppress;
        _voyage?.SetCaptureSuppressed(suppress);
        Player.GetNode<CanvasLayer>("HookPrompts").Visible = !suppress;
        GetNode<CanvasLayer>("Storm/Interaction/Observation").Visible = !suppress;
    }

    private void EndPauseCapture(bool soften = false)
    {
        _pauseCapture?.Cancel();
        SuppressCaptureOverlay(false);
        if (!_presentation.HasBackdrop) return;
        _presentation.ClearBackdrop(soften);
        _pauseFrame?.Dispose();
        _pauseFrame = null;
        _submersion.SetFrozenBackdrop(false);
        _pauseDraw.Resume();
    }

    private void FocusPauseMenu(Session previous)
    {
        if (_debugMenuFocus != null)
        {
            RestoreDebugMenuFocus();
            _debugMenuFocus = null;
            return;
        }
        GetNode<Button>(previous switch
        {
            Session.Settings => "%Settings",
            Session.Logbook => "%Logbook",
            _ => "%Resume",
        }).GrabFocus();
    }

    private void SyncPresentation()
    {
        bool patrol = !VoyageExitOpen && _session == Session.Patrol && !HasDebugControl && !_mouseCaptureSuspended;
        _presentation.SetPresenting(patrol);
        _presentation.SetReading(_session == Session.Logbook);
        _environmentCaptions.SetPresenting(patrol && !(_receiver?.IsListening ?? false));
        _receiver?.SetPaused(!patrol && _session != Session.ReturningToBerth);
        if (_session == Session.ReturningToBerth) _receiver?.CancelListening();
    }

    private void ReleasePresentation()
    {
        if (!IsInstanceValid(_presentation)) return;
        Player.InteractionFocusChanged -= _presentation.ChangeFocus;
        UiText.LanguageChanged -= RefreshPresentationLanguage;
        _settings.PresentationPreferencesChanged -= ApplyInterfacePreferences;
        _settings.ControlPreferencesChanged -= ApplyControlPreferences;
        _stormPresentation.InterfaceWindSampled -= _presentation.SetWind;
        Station.FixtureVoltageSagChanged -= OnInterfaceVoltageSag;
        ReleaseStationReceiver();
        EndPauseCapture();
        _pauseCapture?.Dispose();
        _pauseCapture = null;
    }
}
