using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class PauseRestartTest : WatchStartupTest
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(45);
    protected override bool UseEvacuationCampaign => true;
    private EvacuationDirector Evac => Game.Evacuation;

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup(waitForHome: false);
            await CheckPauseMenuRestart();
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task CheckPauseMenuRestart()
    {
        string saveFile = SaveFileOnDisk();
        Require(Game.Voyage.SaveNow() && File.Exists(saveFile),
            "Could not create a voyage save before verifying pause restart.");
        var menu = await OpenPauseMenu();
        var restart = Game.GetNode<Button>("%RestartVoyage");
        Require(restart.Visible && restart.Text == UiText.Label("UI_RESTART_VOYAGE"),
            "Pause menu did not show the localized Restart button.");
        var prompt = await OpenRestartConfirmation(restart);
        SendKey(Key.Escape);
        await Ticks(2);
        Require(prompt.Kind == null && menu.Visible && restart.HasFocus() && File.Exists(saveFile),
            "Cancelling restart confirmation did not preserve the save or return focus to Restart.");
        prompt = await OpenRestartConfirmation(restart);
        await AwaitRestartFromStartup(() => LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm));
        Require(!Paused && !Root.Disable3D && !File.Exists(saveFile),
            "Confirming restart did not clear the save or restore active 3D patrol state.");
        VerifyFreshColdOpen();
        GD.Print("Pause menu Restart button verified: Crimson confirmation, Cancel focus, cancel preservation, save deletion, and fresh cold open.");
    }

    private void VerifyFreshColdOpen()
    {
        Require(Evac != null && Evac.Phase == EvacuationPhase.OffshoreEscape,
            $"Expected fresh OffshoreEscape after restart, got {Evac?.Phase}.");
        Require(Game.OpeningLanding == Main.OpeningRoute.Offshore && Game.Voyage.OpenedAtSea,
            $"Expected Offshore cold open after restart, got {Game.OpeningLanding}.");
        Require(Math.Abs(Station.Clock.Hour - EvacuationDirector.OpeningHour) < 0.15,
            $"Expected 16:00 opening clock after restart, got {Station.Clock.Hour:F2}.");
        Require(Station.Ocean.CloudWallActive && Station.Ocean.CloudWallStrength >= 0.99f,
            "Restarted cold open did not spawn a mature Cloud Wall.");
        float wallDist = Station.Ocean.CloudWallDistanceAt(Station.GlobalPosition);
        Require(wallDist is > 14200f and < 15200f, $"Expected ~15 km wall distance after restart, got {wallDist:F0} m.");
    }

    private string SaveFileOnDisk() => ProjectSettings.GlobalizePath(
        VoyageRuntime.SavePathForLayout(SavePath, Game.Voyage.Chart.BuoyLayout, Game.Voyage.Chart.ObstacleRevision));

    private async Task<CanvasLayer> OpenPauseMenu()
    {
        var menu = Game.GetNode<CanvasLayer>("PatrolBreak");
        SendKey(Key.Escape);
        await WaitFor(() => menu.Visible && Paused, "Pause menu did not open for restart check.");
        return menu;
    }

    private async Task<LiquidPrompt> OpenRestartConfirmation(Button restart)
    {
        restart.EmitSignal(BaseButton.SignalName.Pressed);
        var prompt = LiquidPromptTestInput.Find(Game);
        Require(prompt.Kind == LiquidPromptKind.RestartVoyage && prompt.ActiveTheme == InkThemePreset.Crimson,
            "Restart confirmation did not use the Crimson prompt theme.");
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.RestartVoyage);
        Require(prompt.ButtonFor(LiquidPromptSlot.Cancel).HasFocus(),
            "Restart confirmation must default focus to Cancel.");
        return prompt;
    }

    private async Task WaitFor(Func<bool> condition, string failure)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > ActionTimeout) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventKey { PhysicalKeycode = key, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
        }
    }
}
