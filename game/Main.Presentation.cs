using Godot;
using System;
using Watcher.Domain.Investigation;

public partial class Main
{
    private const double PauseCaptureTimeoutSeconds = 3d;
    private sealed class PauseView(Camera3D camera)
    {
        private readonly Transform3D _visiblePose = camera.GetGlobalTransformInterpolated();
        private readonly float _visibleFov = camera.Fov;
        private Transform3D _patrolPose;
        private float _patrolFov;
        private PhysicsInterpolationModeEnum _patrolInterpolation;

        internal void Latch()
        {
            (_patrolPose, _patrolFov, _patrolInterpolation) = (camera.Transform, camera.Fov, camera.PhysicsInterpolationMode);
            camera.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
            camera.GlobalTransform = _visiblePose;
            camera.Fov = _visibleFov;
            camera.ResetPhysicsInterpolation();
        }

        internal void Release()
        {
            if (!IsInstanceValid(camera) || !camera.IsInsideTree()) return;
            camera.Transform = _patrolPose;
            camera.Fov = _patrolFov;
            camera.PhysicsInterpolationMode = _patrolInterpolation;
            camera.ResetPhysicsInterpolation();
        }
    }

    private UiPresentationHub _presentation;
    private AcousticCaptions _environmentCaptions;
    private PauseFrameCapture _pauseCapture;
    private PauseFrame _pauseFrame;
    private PauseView _pauseView;
    private bool? _hookLayerWasVisible;
    private readonly Viewport3DSuspension _pauseDraw = new();
    private PatrolStorm _stormPresentation;
    private StationReceiverInteraction _receiver;
    private EvacuationDirector _evacuation;
    private ShiftEpilogueOverlay _epilogue;
    private WatchLogbook _logbook;
    private bool _logbookReturnsToEpilogue;
    private readonly InvestigationJournal _investigation = new();

    private void BindPresentation()
    {
        UiText.ApplyLanguage(_settings.PresentationPreferences.Language);
        _presentation = new() { Name = "PatrolPresentation" };
        AddChild(_presentation);
        _environmentCaptions = new() { Name = "AudioCaptions" };
        AddChild(_environmentCaptions);
        _environmentCaptions.UseSeaInk(_presentation.InkTheme);
        _environmentCaptions.DialogueActiveChanged += OnEnvironmentDialogueActiveChanged;
        Station.Audio.AttachCaptions(_environmentCaptions);
        Station.Audio.BindSessionScope(this);
        Station.Audio.SessionFade.TreePauseFadeCompleted += OnTreePauseFadeCompleted;
        BindPresentationInputs();
        StylePauseMenu();
        UiText.LanguageChanged += RefreshPresentationLanguage;
        if (DisplayServer.GetName() != "headless") _pauseCapture = new();
        if (EnableVoyage) BindStationReceiver();
    }

    private void BindPresentationInputs()
    {
        _settings.UseSessionBackdrop();
        _settings.BindLiquidPrompt(_presentation.Prompts);
        _settings.ApplySeaInkTheme(_presentation.InkTheme, SeaInkAssets.PreviewAperture);
        _settings.InkQualityChanged += OnInkQualityChanged;
        Player.InteractionFocusChanged += _presentation.ChangeFocus;
        Player.InteractionStackChanged += _presentation.ChangeInteractionStack;
        Player.ActionContextChanged += _presentation.ChangeActionContext;
        _presentation.HintDeviceChanged += OnHintDeviceChanged;
        _settings.PresentationPreferencesChanged += ApplyInterfacePreferences;
        ApplyInterfacePreferences(_settings.PresentationPreferences);
        OnInkQualityChanged(_settings.CurrentInkQuality);
        _settings.ControlPreferencesChanged += ApplyControlPreferences;
        ApplyControlPreferences(_settings.ControlPreferences);
        Player.RefreshActionContext();
        _presentation.ChangeActionContext(Player.ActionContext);
        _stormPresentation = GetNode<PatrolStorm>("Storm");
        _stormPresentation.InterfaceWindSampled += OnInterfaceWindSampled;
        Station.FixtureVoltageSagChanged += OnInterfaceVoltageSag;
    }

    private void StylePauseMenu()
    {
        var menu = _breakPanel.GetNode<Control>("Menu");
        _presentation.StyleMenu(menu);
        RefreshPresentationLanguage();
    }

    private void RefreshPresentationLanguage()
    {
        Player.RefreshInteractionStackLanguage();
        GetNode<Label>("%PauseTitle").Text = UiText.Label("UI_PAUSED");
        RefreshKeeperHealth();
        foreach (var (button, key) in new[] { ("%Resume", "UI_RESUME"), ("%Settings", "UI_SETTINGS"),
            ("%SaveAndExit", "UI_SAVE_AND_EXIT"), ("%RecoverVoyage", "UI_RECOVERY"),
            ("%RestartVoyage", "UI_RESTART_VOYAGE"), ("%Tools", "UI_DEBUG"), ("%Logbook", "UI_LOGBOOK") })
            GetNode<Button>(button).Text = UiText.Label(key);
        var observation = GetNode<ObservationPoint>("SettingsView");
        observation.Title = UiText.Label("UI_SETTINGS_PREVIEW_SITE");
        _settings.GetNode<Label>("%PreviewTitle").Text = observation.Title;
        if (_receiver != null || _evacuation != null) RefreshActiveRadioCaption();
        RefreshActiveObjectiveText();
        _presentation.RefreshControls();
    }

    private void ApplyInterfacePreferences(UiPreferences preferences)
    {
        _presentation.Apply(preferences);
        _breakPanel.ApplyPreferences(preferences);
        _logbook?.ApplyAppearance(preferences);
        _environmentCaptions.ApplyAppearance(preferences);
        Player.ShowButtonHints = preferences.ShowButtonHints;
        Player.ApplyInterfaceTextSize(preferences);
        Player.ApplyCameraComfort(preferences.Camera);
        Player.SetLensReducedFlashes(preferences.ReduceFlashes);
        ApplyKeeperHealthPreferences(preferences);
        Station.Ocean.SetReducedFlashes(preferences.ReduceFlashes);
    }

    private void OnInkQualityChanged(InkQualityTier quality)
    {
        _presentation.SetInkQuality(quality);
        _breakPanel.SetQuality(quality);
        _logbook?.SetQuality(quality);
        _keeperHealthOverlay?.SetInkQuality(quality);
        _voyage?.SetInkQuality(quality);
    }

    private void OnInterfaceWindSampled(Vector2 wind, float gale)
    {
        _presentation.SetWind(wind, gale);
        _breakPanel.SetWind(wind, gale);
        _settings.SetWind(wind, gale);
        _logbook?.SetWind(wind, gale);
    }

    private void ApplyControlPreferences(ControlPreferences preferences)
    {
        Player.ApplyControlPreferences(preferences);
        _presentation.RefreshControls();
    }

    private void OnInterfaceVoltageSag(float sag)
    {
        _presentation.SetVoltageSag(sag);
        _receiver?.SetPowerSag(sag);
        _evacuation?.SetPowerSag(sag);
    }

    private void BeginPauseCapture()
    {
        var camera = GetViewport().GetCamera3D()
            ?? throw new InvalidOperationException("The patrol needs an active camera to pause.");
        var view = new PauseView(camera);
        _presentation.ClearBackdrop();
        ApplySession(Session.CapturingPause, _session);
        _pauseView = view;
        view.Latch();
        SuppressCaptureOverlay();
        if (_pauseCapture == null)
        {
            PresentPauseMenu(null);
            return;
        }
        var cloud = MaritimeLight.RendererFor(camera.Environment ?? camera.GetWorld3D().Environment);
        if (IsInstanceValid(cloud)) cloud.Invalidate();
        _pauseCapture.Request(GetViewport(), CompletePauseCapture);
        if (_session == Session.CapturingPause) WatchPauseCapture(view);
    }

    private void WatchPauseCapture(PauseView view)
    {
        var deadline = GetTree().CreateTimer(PauseCaptureTimeoutSeconds, ignoreTimeScale: true);
        deadline.Timeout += () =>
        {
            if (_session == Session.CapturingPause && ReferenceEquals(view, _pauseView))
                FailPauseCapture("The renderer did not deliver a pause frame in time.");
        };
    }

    private void CompletePauseCapture(PauseFrameCapture.Result result)
    {
        switch (result)
        {
            case PauseFrameCapture.Result.Captured captured:
                PresentPauseMenu(captured.Frame);
                break;
            case PauseFrameCapture.Result.Failed failed:
                FailPauseCapture(failed.Detail);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    private void FailPauseCapture(string detail)
    {
        _pauseCapture?.Cancel();
        GD.PushWarning($"The pause menu is opening without a captured frame. {detail}");
        PresentPauseMenu(null);
    }

    private void PresentPauseMenu(PauseFrame frame)
    {
        _pauseFrame = frame;
        _pauseDraw.Suspend(GetViewport());
        _submersion.SetFrozenBackdrop(true);
        _presentation.ShowBackdrop(frame);
        RestoreCaptureOverlay();
        ApplySession(Session.PauseMenu, Session.CapturingPause);
    }

    private void SuppressCaptureOverlay()
    {
        var hooks = Player.GetNode<CanvasLayer>("HookPrompts");
        _hookLayerWasVisible = hooks.Visible;
        hooks.Hide();
        _voyage?.SetCaptureSuppressed(true);
        _performanceOverlay?.SetCaptureSuppressed(true);
    }

    private void RestoreCaptureOverlay()
    {
        if (_hookLayerWasVisible is not { } visible) return;
        Player.GetNode<CanvasLayer>("HookPrompts").Visible = visible;
        _voyage?.SetCaptureSuppressed(false);
        _performanceOverlay?.SetCaptureSuppressed(false);
        _hookLayerWasVisible = null;
    }

    private void EndPauseCapture(bool soften = false)
    {
        _pauseCapture?.Cancel();
        RestoreCaptureOverlay();
        _pauseView?.Release();
        _pauseView = null;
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
        bool worldFrozen = IsWorldFrozen();
        bool defeat = _session == Session.KeeperDefeat;
        _presentation.SetPresenting(patrol);
        if (!patrol && _session == Session.Epilogue)
        {
            _presentation.Story.SetPresenting(true);
            if (_presentation.Objectives.IsFinishingClear) _presentation.Objectives.SetPresenting(true);
        }
        bool unfocusedEyes = _session == Session.WindowUnfocused && !VoyageExitOpen && !HasDebugControl &&
            _keeperHealthOverlay?.Eyes.Closure > 0f;
        _keeperHealthOverlay?.SetPresenting(patrol || defeat || unfocusedEyes, paused: unfocusedEyes);
        _presentation.SetReading(_session == Session.Logbook);
        _environmentCaptions.SetPresenting(patrol && !IsAnyRadioActive());
        SyncDialogueBusy();
        bool receiverPaused = !patrol && _session != Session.ReturningToBerth;
        _receiver?.SetPaused(receiverPaused, deferStreamPause: receiverPaused && (worldFrozen || defeat));
        bool evacPaused = !patrol && _session != Session.ReturningToBerth && _session != Session.Epilogue;
        _evacuation?.SetSessionAudio(evacPaused, deferStreamPause: evacPaused && (worldFrozen || defeat),
            keepMusicLooping: defeat && !worldFrozen, defeatSuspended: defeat);
        if (_session == Session.ReturningToBerth) _receiver?.CancelListening();
    }

    private void OnTreePauseFadeCompleted()
    {
        _receiver?.CommitDeferredStreamPause();
        _evacuation?.CommitDeferredStreamPause();
    }

    private void ReleasePresentation()
    {
        if (!IsInstanceValid(_presentation)) return;
        Player.InteractionFocusChanged -= _presentation.ChangeFocus;
        Player.InteractionStackChanged -= _presentation.ChangeInteractionStack;
        Player.ActionContextChanged -= _presentation.ChangeActionContext;
        _presentation.HintDeviceChanged -= OnHintDeviceChanged;
        UiText.LanguageChanged -= RefreshPresentationLanguage;
        _settings.PresentationPreferencesChanged -= ApplyInterfacePreferences;
        _settings.ControlPreferencesChanged -= ApplyControlPreferences;
        _settings.InkQualityChanged -= OnInkQualityChanged;
        _stormPresentation.InterfaceWindSampled -= OnInterfaceWindSampled;
        Station.FixtureVoltageSagChanged -= OnInterfaceVoltageSag;
        if (IsInstanceValid(_environmentCaptions))
            _environmentCaptions.DialogueActiveChanged -= OnEnvironmentDialogueActiveChanged;
        if (IsInstanceValid(Station?.Audio))
        {
            Station.Audio.SessionFade.TreePauseFadeCompleted -= OnTreePauseFadeCompleted;
            Station.Audio.SessionFade.ReleaseScope();
        }
        ReleaseStationReceiver();
        ReleaseEvacuation();
        EndPauseCapture();
        _pauseCapture?.Dispose();
        _pauseCapture = null;
    }
}
