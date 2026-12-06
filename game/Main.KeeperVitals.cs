using Godot;
using Watcher.Domain.Keeper;

public partial class Main
{
    private enum DefeatPhase { Idle, Falling, ClosingEyes, Restoring, OpeningEyes }

    private const float DefeatFallSeconds = .65f;
    private const float EyeCloseSeconds = .58f;
    private const float EyeOpenSeconds = .85f;
    private const float OpeningEyeHoldSeconds = .16f;
    private const float OpeningEyeOpenSeconds = 1.05f;
    private KeeperHealthOverlay _keeperHealthOverlay;
    private Label _keeperHealthLabel;
    private DefeatPhase _defeatPhase;
    private float _defeatTime;

    private void BindKeeperVitals()
    {
        if (!EnableVoyage) return;
        _keeperHealthLabel = GetNode<Label>("%KeeperHealth");
        _keeperHealthOverlay = new() { Name = "KeeperHealthOverlay" };
        AddChild(_keeperHealthOverlay);
        _keeperHealthOverlay.SetPresenting(false);
        Player.VitalityEnabled = true;
        Player.Vitals.HealthChanged += OnKeeperHealthChanged;
    }

    private void BeginOpeningEyeWake() =>
        _keeperHealthOverlay?.Eyes.OpenFromBlack(OpeningEyeHoldSeconds, OpeningEyeOpenSeconds);

    private void ReleaseKeeperVitals()
    {
        if (_keeperHealthOverlay == null) return;
        Player.Vitals.HealthChanged -= OnKeeperHealthChanged;
        if (_voyage != null) _voyage.Remarks.Emitted -= PresentKeeperRemark;
        if (_defeatPhase is DefeatPhase.Falling or DefeatPhase.ClosingEyes) Player.DefeatRagdoll.End();
    }

    private void ApplyKeeperHealthPreferences(UiPreferences preferences)
    {
        if (_keeperHealthOverlay == null) return;
        _keeperHealthOverlay.SetTextScale(preferences.TextScale);
        _keeperHealthOverlay.Present(Player.Vitals.Health, false, preferences.ReducedMotion || preferences.ReduceFlashes);
    }

    private void RefreshKeeperHealth()
    {
        if (_keeperHealthLabel == null) return;
        _keeperHealthLabel.Text = UiText.Format("UI_KEEPER_HEALTH", KeeperHealthOverlay.DisplayPercent(Player.Vitals.Health));
        _keeperHealthLabel.Show();
    }

    private void OnKeeperHealthChanged(float health)
    {
        var preferences = _settings.PresentationPreferences;
        bool showReadout = _session == Session.Patrol && Player.HasControlInput && health > 0f &&
            Player.Vitals.LastChangeReason != HealthChangeReason.Regeneration;
        _keeperHealthOverlay.Present(health, showReadout,
            preferences.ReducedMotion || preferences.ReduceFlashes);
        if (health <= 0f && _defeatPhase == DefeatPhase.Idle) Callable.From(BeginKeeperDefeat).CallDeferred();
    }

    private void BeginKeeperDefeat()
    {
        if (!IsInsideTree() || _defeatPhase != DefeatPhase.Idle || !Player.Vitals.IsDown) return;
        CancelActivePromptsForDefeat();
        var eye = Player.Lens.GetGlobalTransformInterpolated();
        float fov = Player.Lens.Fov;
        var velocity = Player.Velocity + Player.GetPlatformVelocity();
        _defeatPhase = DefeatPhase.Falling;
        _defeatTime = DefeatFallSeconds;
        Player.ReleaseKeeperForDefeat();
        SetSession(Session.KeeperDefeat);
        Station.Audio.SessionFade.SetDefeatWorldMuted(true, ImmersionAudio.DeathFadeOutSeconds);
        Player.Lens.MakeCurrent();
        Player.DefeatRagdoll.Begin(eye, velocity);
        Player.Lens.Fov = fov;
    }

    private void CancelActivePromptsForDefeat()
    {
        _exitSettlementRemaining = 0d;
        _presentation.Prompts.ResetImmediate();
        if (_session == Session.ReturningToBerth) _voyage?.CancelMenuRecovery();
    }

    private void StepKeeperDefeat(float delta)
    {
        if (_defeatPhase is DefeatPhase.Falling or DefeatPhase.ClosingEyes)
            Player.DefeatRagdoll.Present(delta, Player.Comfort.ReducedMotion);
        switch (_defeatPhase)
        {
            case DefeatPhase.Falling when (_defeatTime -= delta) <= 0f:
                _defeatPhase = DefeatPhase.ClosingEyes;
                _keeperHealthOverlay.Eyes.Close(EyeCloseSeconds);
                break;
            case DefeatPhase.ClosingEyes when _keeperHealthOverlay.Eyes.IsClosed:
                Player.DefeatRagdoll.End();
                _receiver?.CancelListening();
                _evacuation?.ResetTransientAudioForRestore();
                if (_voyage != null)
                {
                    _voyage.RestoreKeeperCheckpoint();
                    _defeatPhase = DefeatPhase.Restoring;
                }
                else
                {
                    SpawnPlayer();
                    Player.Vitals.Restore(KeeperVitals.FullHealth);
                    BeginOpeningEyesAfterRestore();
                }
                break;
            case DefeatPhase.Restoring:
                StepKeeperRestore();
                break;
            case DefeatPhase.OpeningEyes when _keeperHealthOverlay.Eyes.IsOpen:
                _defeatPhase = DefeatPhase.Idle;
                SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
                break;
        }
    }

    private void StepKeeperRestore()
    {
        if (_voyage.IsPlacing)
        {
            if (_voyage.KeeperCheckpointNeedsRetry) ShowKeeperRestoreRetry();
            return;
        }
        if (_presentation.Prompts.Kind == LiquidPromptKind.KeeperRestore) _presentation.Prompts.Dismiss();
        Player.PresentRecoveredKeeper();
        BeginOpeningEyesAfterRestore();
    }

    private void BeginOpeningEyesAfterRestore()
    {
        _defeatPhase = DefeatPhase.OpeningEyes;
        _keeperHealthOverlay.Eyes.Open(EyeOpenSeconds);
        Station.Audio.SessionFade.SetDefeatWorldMuted(false, ImmersionAudio.WakeFadeInSeconds);
    }

    private void ShowKeeperRestoreRetry()
    {
        var prompt = _presentation.Prompts;
        if (prompt.Kind == LiquidPromptKind.KeeperRestore) return;
        prompt.Dismiss();
        prompt.Present(LiquidPromptKind.KeeperRestore, new(UiText.Label("UI_VOYAGE_LOADING_LANDING"),
            _voyage.KeeperCheckpointBlockReason(), new(UiText.Label("UI_RETRY_LANDING"), _voyage.RetrySavePlacement),
            Alternative: new(UiText.Label("UI_EXIT_WITHOUT_SAVING"), RequestVoyageExit)));
    }

    private void PresentKeeperRemark(PlayerRemark remark)
    {
        if (string.IsNullOrEmpty(remark.TranslationKey) || _receiver?.IsListening == true || _session != Session.Patrol) return;
        if (_evacuation != null && !string.IsNullOrEmpty(remark.TransmissionId))
        {
            if (!_evacuation.Radio.IsPlaying)
                _evacuation.Radio.PlayCue(remark.TransmissionId, remark.TranslationKey, interrupt: false);
            return;
        }
        string cue = UiText.Subtitle(remark.TranslationKey);
        _environmentCaptions.ShowCue(cue, seconds: 3.5f, priority: AcousticCaptionPriority.Dialogue);
    }
}
