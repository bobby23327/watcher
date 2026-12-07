using Godot;
using SaveOutcome = VoyageRuntime.SaveOutcome;

public partial class Main
{
    private const double ExitSettlementSeconds = 8d;
    private Label _saveCardPack;
    private bool _previousAutoAcceptQuit;
    private double _exitSettlementRemaining;
    private bool VoyageExitOpen => _presentation?.Prompts.Kind == LiquidPromptKind.VoyageExit;
    private bool WaitingForExitSettlement => _exitSettlementRemaining > 0d;

    private void BindVoyageExitMenu(Button save)
    {
        _saveCardPack = GetNode<Label>("%SaveCardPack");
        save.Pressed += () => RequestVoyageExit(save);
    }

    private void BindVoyageExitWindow()
    {
        _previousAutoAcceptQuit = GetTree().AutoAcceptQuit;
        GetTree().AutoAcceptQuit = false;
        _window.CloseRequested += RequestVoyageExit;
    }

    private void ReleaseVoyageExitWindow()
    {
        if (!EnableVoyage || !IsInstanceValid(_window)) return;
        _window.CloseRequested -= RequestVoyageExit;
        GetTree().AutoAcceptQuit = _previousAutoAcceptQuit;
    }

    private void RefreshSaveCardPack()
    {
        if (_voyage == null) return;
        _saveCardPack.Text = UiText.Format("UI_SAVE_CARDS_REMAINING", _voyage.Supplies.SaveCards);
        _saveCardPack.Show();
    }

    private void RequestVoyageExit() => RequestVoyageExit(null);

    private void RequestVoyageExit(Button opener)
    {
        // The covered opening has no new player progress to save and placement needs live physics.
        if (!OpeningComplete || _session is Session.Opening or Session.KeeperDefeat || Player.Vitals.IsDown)
        {
            GetTree().Quit();
            return;
        }
        if (!VoyageExitOpen) AttemptVoyageExit(opener);
    }

    private void AttemptVoyageExit(Button opener = null)
    {
        var outcome = _voyage.SaveForExit();
        if (outcome == SaveOutcome.Saved)
        {
            GetTree().Quit();
            return;
        }
        ShowExitBlocked(outcome, opener);
    }

    private void ShowExitBlocked(SaveOutcome outcome, Button opener = null)
    {
        _exitSettlementRemaining = 0d;
        var prompt = _presentation.Prompts;
        var message = VoyageRuntime.SaveNotice(outcome);
        if (VoyageExitOpen)
        {
            prompt.SetMessage(message);
            prompt.SetConfirmAvailable(true);
        }
        else
        {
            _settings.DismissSettingsPrompt();
            prompt.Dismiss();
            prompt.Present(LiquidPromptKind.VoyageExit, new(UiText.Label("UI_SAVE_AND_EXIT"), message,
                new(UiText.Label("UI_RETRY_VOYAGE_SAVE"), RetryVoyageExit, KeepOpen: true),
                new(UiText.Label("UI_CANCEL"), CancelVoyageExit),
                new(UiText.Label("UI_EXIT_WITHOUT_SAVING"), ExitWithoutSaving)), opener);
        }
        RefreshVoyageExitState();
    }

    private void RetryVoyageExit()
    {
        if (WaitingForExitSettlement) return;
        if (!_voyage.IsSavePending)
        {
            AttemptVoyageExit();
            return;
        }
        _voyage.RetrySavePlacement();
        _exitSettlementRemaining = ExitSettlementSeconds;
        _presentation.Prompts.SetConfirmAvailable(false);
        _presentation.Prompts.SetMessage(UiText.Label("UI_VOYAGE_SAVE_WAITING"));
        RefreshVoyageExitState();
    }

    private void AdvanceVoyageExit(double delta)
    {
        if (!WaitingForExitSettlement) return;
        if (!_voyage.IsSavePending)
        {
            _exitSettlementRemaining = 0d;
            AttemptVoyageExit();
            return;
        }
        _exitSettlementRemaining -= delta;
        if (!WaitingForExitSettlement) ShowExitBlocked(SaveOutcome.AwaitingPlacement);
    }

    private void CancelVoyageExit()
    {
        _exitSettlementRemaining = 0d;
        RefreshVoyageExitState();
        if (_session == Session.PauseMenu) GetNode<Button>("%SaveAndExit").GrabFocus();
    }

    private void ExitWithoutSaving() => GetTree().Quit();

    private void RefreshVoyageExitState()
    {
        UpdateSessionPhysics();
        ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
        SyncPresentation();
    }
}
