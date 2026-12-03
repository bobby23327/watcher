using Godot;
using SaveOutcome = VoyageRuntime.SaveOutcome;

public partial class Main
{
    private const double ExitSettlementSeconds = 8d;
    private static readonly Vector2I ExitDialogMinimumSize = new(560, 165);
    private ConfirmationDialog _exitDialog;
    private Label _saveCardPack;
    private bool _previousAutoAcceptQuit;
    private double _exitSettlementRemaining;
    private bool VoyageExitOpen => _exitDialog?.Visible == true;
    private bool WaitingForExitSettlement => _exitSettlementRemaining > 0d;

    private void BindVoyageExitMenu(Button save)
    {
        _saveCardPack = GetNode<Label>("%SaveCardPack");
        _exitDialog = GetNode<ConfirmationDialog>("%VoyageExitBlocked");
        _exitDialog.Theme = _presentation.InkTheme;
        _exitDialog.Title = UiText.Label("UI_SAVE_AND_EXIT");
        _exitDialog.OkButtonText = UiText.Label("UI_RETRY_VOYAGE_SAVE");
        _exitDialog.CancelButtonText = UiText.Label("UI_CANCEL");
        _exitDialog.Confirmed += RetryVoyageExit;
        _exitDialog.Canceled += CancelVoyageExit;
        _exitDialog.WindowInput += OnVoyageExitInput;
        var discard = _exitDialog.AddButton(UiText.Label("UI_EXIT_WITHOUT_SAVING"));
        discard.Name = "ExitWithoutSaving";
        discard.Pressed += ExitWithoutSaving;
        save.Pressed += RequestVoyageExit;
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

    private void RequestVoyageExit()
    {
        if (Player.Vitals.IsDown || _session == Session.KeeperDefeat)
        {
            GetTree().Quit();
            return;
        }
        if (!VoyageExitOpen) AttemptVoyageExit();
    }

    private void AttemptVoyageExit()
    {
        var outcome = _voyage.SaveForExit();
        if (outcome == SaveOutcome.Saved)
        {
            GetTree().Quit();
            return;
        }
        ShowExitBlocked(outcome);
    }

    private void ShowExitBlocked(SaveOutcome outcome)
    {
        _exitSettlementRemaining = 0d;
        _exitDialog.GetOkButton().Disabled = false;
        _exitDialog.DialogText = VoyageRuntime.SaveNotice(outcome);
        if (!VoyageExitOpen)
        {
            if (_confirmRecovery.Visible) _confirmRecovery.Hide();
            _exitDialog.PopupCentered(ExitDialogMinimumSize);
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
        _exitDialog.GetOkButton().Disabled = true;
        _exitDialog.DialogText = UiText.Label("UI_VOYAGE_SAVE_WAITING");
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
        _exitDialog.Hide();
        _exitSettlementRemaining = 0d;
        RefreshVoyageExitState();
        if (_session == Session.PauseMenu) GetNode<Button>("%SaveAndExit").GrabFocus();
    }

    private void ExitWithoutSaving() => GetTree().Quit();

    private void OnVoyageExitInput(InputEvent input)
    {
        Player.ReceiveInteractionInput(input, acceptsInput: false);
        if (input is not InputEventJoypadButton { Pressed: true } button ||
            !(button.ButtonIndex == JoyButton.Start || input.IsActionPressed("ui_cancel"))) return;
        _exitDialog.SetInputAsHandled();
        CancelVoyageExit();
    }

    private void RefreshVoyageExitState()
    {
        UpdateSessionPhysics();
        ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
        SyncPresentation();
    }
}
