using Godot;
using System;

public partial class SettingsPanel
{
    private const double DisplayTrialSeconds = 15;
    private const double DisplayPollSeconds = 0.25;
    private const ulong DisplaySettleMilliseconds = 750;
    private const ulong MillisecondsPerSecond = 1000;
    private ConfirmationDialog _displayCountdown, _backPrompt, _resetPrompt;
    private Timer _displayTimer;
    private Label _status;
    private WindowTrial _windowTrial;
    private Button _discardButton;
    private string _locale;

    private sealed record WindowTrial(Rect2I ScreenBounds, Vector2I Position, ulong Started);

    private void BindDialogs()
    {
        _status = GetNode<Label>("%Status");
        _displayCountdown = MakeDialog("DisplayConfirmation", KeepDisplay, RevertDisplayTrial);
        _backPrompt = MakeDialog("ReturnConfirmation", SaveAndClose, FocusActiveTab);
        _resetPrompt = MakeDialog("ResetConfirmation", ResetAll, FocusActiveTab);
        _discardButton = _backPrompt.AddButton("", false, "discard");
        _backPrompt.CustomAction += action => { if (action == "discard") { _backPrompt.Hide(); Cancel(); } };
        _displayTimer = new Timer { ProcessMode = ProcessModeEnum.Always, IgnoreTimeScale = true, WaitTime = DisplayPollSeconds };
        _displayTimer.Timeout += UpdateDisplayTrial;
        AddChild(_displayTimer);
    }

    private ConfirmationDialog MakeDialog(string name, Action confirm, Action cancel)
    {
        var dialog = new ConfirmationDialog { Name = name, ProcessMode = ProcessModeEnum.Always };
        dialog.Confirmed += confirm;
        dialog.Canceled += cancel;
        dialog.WindowInput += input => CancelWithPad(dialog, input);
        AddChild(dialog);
        return dialog;
    }

    private static void CancelWithPad(ConfirmationDialog dialog, InputEvent input)
    {
        if (input is not InputEventJoypadButton || !input.IsActionPressed("ui_cancel")) return;
        dialog.SetInputAsHandled();
        dialog.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);
    }

    internal bool HandleControlInput(InputEvent input) => Visible && _controls is ISettingsInput controls &&
        controls.HandleInput(input);

    private bool CancelPageInput() => _controls is ISettingsInput controls && controls.HandleBack();

    private void RefreshActionText()
    {
        _tabs[(int)Page.Controls].Text = ReleaseLabel("操作", "Controls");
        GetNode<Label>("%ShortcutHint").Text = ReleaseLabel("Esc / Start / B  返回", "Esc / Start / B  Back");
        GetNode<Button>("%Done").Text = ReleaseLabel("保存", "Save");
        GetNode<Button>("%ResetPage").Text = ReleaseLabel("重置本页", "Reset page");
        GetNode<Button>("%ResetAll").Text = ReleaseLabel("重置全部", "Reset all");
    }

    private void ShowBackPrompt()
    {
        ConfigureDialog(_backPrompt, ReleaseLabel("保存设置？", "Save settings?"),
            ReleaseLabel("你有尚未保存的设置。", "You have unsaved settings."),
            ReleaseLabel("保存", "Save"), ReleaseLabel("继续编辑", "Keep editing"));
        _discardButton.Text = ReleaseLabel("放弃", "Discard");
        _backPrompt.PopupCentered();
        _backPrompt.GetCancelButton().GrabFocus();
    }

    private void PromptResetAll()
    {
        ConfigureDialog(_resetPrompt, ReleaseLabel("重置所有设置？", "Reset all settings?"),
            ReleaseLabel("恢复各页的默认值，然后可以试用或保存。", "Restore every page to its defaults, then preview or save them."),
            ReleaseLabel("恢复默认", "Restore defaults"), ReleaseLabel("取消", "Cancel"));
        _resetPrompt.PopupCentered();
        _resetPrompt.GetCancelButton().GrabFocus();
    }

    private static void ConfigureDialog(ConfirmationDialog dialog, string title, string message, string ok, string cancel)
    {
        dialog.Title = title;
        dialog.DialogText = message;
        dialog.OkButtonText = ok;
        dialog.CancelButtonText = cancel;
    }

    private void StartDisplayTrial()
    {
        if (_windowTrial != null) return;
        _windowTrial = new(_display.ScreenBounds, _display.WindowPosition, Time.GetTicksMsec());
        _display.ApplyWindowOptions(_draft);
        ConfigureDialog(_displayCountdown, ReleaseLabel("保留显示设置？", "Keep display settings?"),
            TrialMessage((int)DisplayTrialSeconds), ReleaseLabel("保留", "Keep"), ReleaseLabel("恢复", "Revert"));
        _displayCountdown.PopupCentered();
        _displayCountdown.GetCancelButton().GrabFocus();
        _displayTimer.Start();
    }

    private void UpdateDisplayTrial()
    {
        if (_windowTrial == null) return;
        ulong elapsed = Time.GetTicksMsec() - _windowTrial.Started;
        if (elapsed >= DisplayTrialSeconds * MillisecondsPerSecond || _display.ScreenBounds != _windowTrial.ScreenBounds ||
            (elapsed >= DisplaySettleMilliseconds && !_display.WindowMatches(_draft)))
        {
            RevertDisplayTrial();
            return;
        }
        var text = TrialMessage((int)Math.Ceiling(DisplayTrialSeconds - elapsed / (double)MillisecondsPerSecond));
        if (_displayCountdown.DialogText != text) _displayCountdown.DialogText = text;
    }

    private static string TrialMessage(int seconds) => ReleaseLabel(
        $"将在 {seconds} 秒后恢复原显示设置。", $"Previous display settings return in {seconds} seconds.");

    private void KeepDisplay()
    {
        if (_windowTrial == null) return;
        if (!_display.WindowMatches(_draft) || _display.ScreenBounds != _windowTrial.ScreenBounds)
        {
            RevertDisplayTrial();
            return;
        }
        try
        {
            PersistDisplay();
            EndDisplayTrial();
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            RevertDisplayTrial();
            ShowFailure(failure);
        }
    }

    private void PersistDisplay()
    {
        using var actual = new ConfigFile();
        _display.Capture(actual);
        using var saved = SettingsStorage.Load(ConfigPath);
        DisplaySettingsPage.CopyWindowOptions(actual, saved);
        SettingsStorage.Save(ConfigPath, saved, _recoveredConfig);
        DisplaySettingsPage.CopyWindowOptions(actual, _baseline);
        DisplaySettingsPage.CopyWindowOptions(actual, _draft);
        DisplaySettingsPage.CopyWindowOptions(actual, _applied);
        _display.Edit(_draft);
        _recoveredConfig = false;
    }

    private void RevertDisplayTrial()
    {
        if (_windowTrial == null) return;
        _display.RestoreWindow(_baseline, _windowTrial.ScreenBounds, _windowTrial.Position);
        using var actual = new ConfigFile();
        _display.Capture(actual);
        DisplaySettingsPage.CopyWindowOptions(actual, _baseline);
        DisplaySettingsPage.CopyWindowOptions(actual, _draft);
        DisplaySettingsPage.CopyWindowOptions(actual, _applied);
        _display.Edit(_draft);
        EndDisplayTrial();
    }

    private void EndDisplayTrial()
    {
        _windowTrial = null;
        _displayTimer.Stop();
        _displayCountdown.Hide();
        FocusActiveTab();
    }

    private void FocusActiveTab()
    {
        if (Visible) _tabs[(int)_activePage].GrabFocus();
    }

    private void ShowFailure(Exception failure)
    {
        GD.PushWarning(failure.Message);
        ShowStatus(ReleaseLabel("未能保存设置。你的改动仍可重试。", "Settings could not be saved. Your changes are available to retry."));
    }

    private void ShowStatus(string text) { _status.Text = text; _status.Show(); }

    internal static string ReleaseLabel(string chinese, string english) =>
        TranslationServer.GetLocale().StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? chinese : english;
}

internal interface ISettingsInput
{
    bool HandleBack();
    bool HandleInput(InputEvent input);
}
