using Godot;
using System;
using System.Collections.Generic;

public partial class SettingsPanel
{
    private const double DisplayTrialSeconds = 15;
    private const double DisplayPollSeconds = 0.25;
    private const ulong DisplaySettleMilliseconds = 750;
    private const ulong MillisecondsPerSecond = 1000;
    private static readonly PromptText SaveQuestion = new("保存设置？", "Save settings?");
    private static readonly PromptText UnsavedDraft = new("你有尚未保存的设置。", "You have unsaved settings.");
    private static readonly PromptText SaveChoice = new("保存", "Save");
    private static readonly PromptText KeepEditing = new("继续编辑", "Keep editing");
    private static readonly PromptText DiscardChoice = new("放弃", "Discard");
    private static readonly PromptText ResetQuestion = new("重置所有设置？", "Reset all settings?");
    private static readonly PromptText ResetExplanation = new("恢复各页的默认值，然后可以试用或保存。",
        "Restore every page to its defaults, then preview or save them.");
    private static readonly PromptText RestoreDefaults = new("恢复默认", "Restore defaults");
    private static readonly PromptText DisplayQuestion = new("保留显示设置？", "Keep display settings?");
    private static readonly PromptText DisplayCountdown = new("将在 {0} 秒后恢复原显示设置。",
        "Previous display settings return in {0} seconds.");
    private static readonly PromptText KeepDisplayChoice = new("保留", "Keep");
    private static readonly PromptText RevertDisplayChoice = new("恢复", "Revert");
    private static readonly PromptText[] DialogCopy = [SaveQuestion, UnsavedDraft, SaveChoice, KeepEditing,
        DiscardChoice, ResetQuestion, ResetExplanation, RestoreDefaults, DisplayQuestion, DisplayCountdown,
        KeepDisplayChoice, RevertDisplayChoice];
    private LiquidPrompt _prompt;
    private Timer _displayTimer;
    private Label _status;
    private WindowTrial _windowTrial;
    private string _locale;

    private sealed record WindowTrial(Rect2I ScreenBounds, Vector2I Position, ulong Started);

    private readonly record struct PromptText(string Chinese, string English)
    {
        internal string Current => ReleaseLabel(Chinese, English);
        internal string For(UiLanguage language) => language == UiLanguage.Chinese ? Chinese : English;
    }

    internal static IEnumerable<string> PromptCopy(UiLanguage language)
    {
        foreach (var text in DialogCopy) yield return text.For(language);
    }

    private void BindDialogs()
    {
        _status = GetNode<Label>("%Status");
        _displayTimer = new Timer { ProcessMode = ProcessModeEnum.Always, IgnoreTimeScale = true, WaitTime = DisplayPollSeconds };
        _displayTimer.Timeout += UpdateDisplayTrial;
        AddChild(_displayTimer);
    }

    internal void BindLiquidPrompt(LiquidPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (_prompt != null) throw new InvalidOperationException("The settings prompt is already bound.");
        _prompt = prompt;
    }

    private LiquidPrompt Prompt => _prompt ?? throw new InvalidOperationException("Bind the settings prompt before use.");

    private bool HasSettingsPrompt => _prompt?.Kind is LiquidPromptKind.DisplayTrial or
        LiquidPromptKind.SettingsBack or LiquidPromptKind.SettingsReset;

    internal void DismissSettingsPrompt()
    {
        if (_windowTrial != null) RevertDisplayTrial();
        if (HasSettingsPrompt) _prompt.Dismiss();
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
        Prompt.Present(LiquidPromptKind.SettingsBack, new(SaveQuestion.Current, UnsavedDraft.Current,
            new(SaveChoice.Current, SaveAndClose), new(KeepEditing.Current, FocusActiveTab),
            new(DiscardChoice.Current, Cancel), LiquidPromptSlot.Cancel));
    }

    private void PromptResetAll()
    {
        Prompt.Present(LiquidPromptKind.SettingsReset, new(ResetQuestion.Current, ResetExplanation.Current,
            new(RestoreDefaults.Current, ResetAll), new(UiText.Label("UI_CANCEL"), FocusActiveTab),
            InitialFocus: LiquidPromptSlot.Cancel),
            GetNode<Button>("%ResetAll"));
    }

    private void StartDisplayTrial()
    {
        if (_windowTrial != null) return;
        _windowTrial = new(_display.ScreenBounds, _display.WindowPosition, Time.GetTicksMsec());
        _display.ApplyWindowOptions(_draft);
        Prompt.Present(LiquidPromptKind.DisplayTrial, new(DisplayQuestion.Current, TrialMessage((int)DisplayTrialSeconds),
            new(KeepDisplayChoice.Current, KeepDisplay), new(RevertDisplayChoice.Current, RevertDisplayTrial),
            InitialFocus: LiquidPromptSlot.Cancel));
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
        Prompt.SetMessage(text);
    }

    private static string TrialMessage(int seconds) => string.Format(DisplayCountdown.Current, seconds);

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
        if (_prompt.Kind == LiquidPromptKind.DisplayTrial) _prompt.Dismiss();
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
