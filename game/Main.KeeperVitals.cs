using Godot;

public partial class Main
{
    private enum DefeatPhase { Idle, Falling, ClosingEyes, Restarting }

    private const float DefeatFallSeconds = .65f;
    private const float EyeCloseSeconds = .52f;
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
        _keeperHealthOverlay.Present(health, _session == Session.Patrol && Player.HasControlInput && health > 0f,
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
                _defeatPhase = DefeatPhase.Restarting;
                RestartShift();
                break;
        }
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
