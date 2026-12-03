using Godot;

public partial class Main
{
    private enum DefeatPhase { Idle, Falling, ClosingEyes, Restoring, OpeningEyes }

    private const float DefeatFallSeconds = .65f;
    private const float EyeCloseSeconds = .52f;
    private const float EyeOpenSeconds = .72f;
    private KeeperHealthOverlay _keeperHealthOverlay;
    private Label _keeperHealthLabel;
    private DefeatPhase _defeatPhase;
    private float _defeatTime;
    private AcceptDialog _keeperRestoreRetry;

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
                _voyage.RestoreKeeperCheckpoint();
                _defeatPhase = DefeatPhase.Restoring;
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
        _keeperRestoreRetry?.Hide();
        Player.PresentRecoveredKeeper();
        _defeatPhase = DefeatPhase.OpeningEyes;
        _keeperHealthOverlay.Eyes.Open(EyeOpenSeconds);
    }

    private void ShowKeeperRestoreRetry()
    {
        if (_keeperRestoreRetry == null)
        {
            _keeperRestoreRetry = new()
            {
                Name = "KeeperRestoreRetry", Theme = _presentation.InkTheme, ProcessMode = ProcessModeEnum.Always,
            };
            _keeperRestoreRetry.Confirmed += _voyage.RetrySavePlacement;
            AddChild(_keeperRestoreRetry);
            _keeperRestoreRetry.AddButton(UiText.Label("UI_EXIT_WITHOUT_SAVING")).Pressed += RequestVoyageExit;
        }
        if (_keeperRestoreRetry.Visible) return;
        _keeperRestoreRetry.Title = UiText.Label("UI_VOYAGE_LOADING_LANDING");
        _keeperRestoreRetry.DialogText = _voyage.KeeperCheckpointBlockReason();
        _keeperRestoreRetry.PopupCentered();
    }

    private void PresentKeeperRemark(PlayerRemark remark)
    {
        if (_receiver?.IsListening == true || _session != Session.Patrol) return;
        string cue = UiText.Subtitle(remark.TranslationKey);
        _environmentCaptions.ShowCue(cue, seconds: 3.5f, priority: AcousticCaptionPriority.Dialogue);
    }
}
