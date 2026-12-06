using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class EyeTransitionTest : WatchStartupTest
{
    private const int TimeoutMilliseconds = 20_000;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    protected override bool UseEvacuationCampaign => true;

    protected override async Task RunTest()
    {
        Root.HdrOutputRequested = false;
        CheckNonlinearCurves();
        CheckValidationAndReversals();
        try
        {
            await OpenFromStartup(waitForHome: false);
            await CheckOpeningWakeFromBlack();
            await CheckPauseInterruptDuringOpening();
            await CheckFocusPausePreservesCover();
        }
        finally { await ClosePatrol(); }
        GD.Print("Eye transition passed nonlinear open/close curves, opening wake from black, pause hiding, and focus-loss hold.");
        Quit();
    }

    private static void CheckNonlinearCurves()
    {
        var eyes = new EyeTransition();
        Require(eyes.IsOpen && !eyes.IsMoving && !eyes.IsClosing && eyes.Closure == 0f,
            "EyeTransition must start fully open.");

        eyes.OpenFromBlack(0.2, 1.0);
        Require(eyes.Closure == 1f && eyes.IsMoving && !eyes.IsOpen && !eyes.IsClosed && !eyes.IsClosing,
            "OpenFromBlack must begin completely closed and moving toward open.");
        eyes.Advance(0.1);
        Require(eyes.Closure == 1f, "OpenFromBlack moved before the black hold elapsed.");
        eyes.Advance(0.1);
        Require(eyes.Closure == 1f, "OpenFromBlack should still be at full closure at the end of the hold.");

        eyes.Advance(0.25);
        float open25 = eyes.Closure;
        eyes.Advance(0.25);
        float open50 = eyes.Closure;
        eyes.Advance(0.25);
        float open75 = eyes.Closure;
        eyes.Advance(0.25);
        Require(open25 < 1f && open50 < open25 && open75 < open50 && eyes.IsOpen,
            $"Opening closure must decrease monotonically ({open25:F3} -> {open50:F3} -> {open75:F3} -> {eyes.Closure:F3}).");
        float firstHalfOpened = 1f - open50;
        float secondHalfOpened = open50;
        Require(firstHalfOpened < 0.25f && secondHalfOpened > firstHalfOpened * 3f,
            $"Opening curve was not strongly nonlinear slow-to-fast (firstHalf={firstHalfOpened:F3}, secondHalf={secondHalfOpened:F3}).");

        eyes.Close(1.0f);
        Require(eyes.IsClosing && eyes.IsMoving, "Close must enter closing state.");
        eyes.Advance(0.25);
        float close25 = eyes.Closure;
        eyes.Advance(0.25);
        float close50 = eyes.Closure;
        eyes.Advance(0.25);
        float close75 = eyes.Closure;
        eyes.Advance(0.25);
        Require(close25 > 0f && close50 > close25 && close75 > close50 && eyes.IsClosed,
            $"Closing closure must increase monotonically ({close25:F3} -> {close50:F3} -> {close75:F3} -> {eyes.Closure:F3}).");
        float firstHalfClosed = close50;
        float secondHalfClosed = 1f - close50;
        Require(firstHalfClosed > 0.75f && firstHalfClosed > secondHalfClosed * 3f,
            $"Closing curve was not strongly nonlinear fast-to-slow (firstHalf={firstHalfClosed:F3}, secondHalf={secondHalfClosed:F3}).");
    }

    private static void CheckValidationAndReversals()
    {
        var eyes = new EyeTransition();
        ExpectOutOfRange(() => eyes.Close(-0.1f), "negative Close");
        ExpectOutOfRange(() => eyes.Open(float.NaN), "NaN Open");
        ExpectOutOfRange(() => eyes.OpenFromBlack(-0.05f, 0.5f), "negative hold");
        ExpectOutOfRange(() => eyes.OpenFromBlack(0.1f, float.PositiveInfinity), "infinite open");
        ExpectOutOfRange(() => eyes.Advance(-0.01), "negative Advance");

        eyes.OpenFromBlack(0f, 0f);
        Require(eyes.IsOpen && !eyes.IsMoving, "Zero-duration OpenFromBlack must finish immediately.");

        eyes.Close(1.0f);
        eyes.Advance(0.2);
        float midClose = eyes.Closure;
        eyes.Open(0.5f);
        Require(Mathf.IsEqualApprox(eyes.Closure, midClose, 1e-5f) && !eyes.IsClosing,
            "Mid-transition reversal to Open jumped closure.");
        eyes.Advance(0.25);
        Require(eyes.Closure < midClose && eyes.Closure > midClose * 0.5f,
            $"Reversed Open did not follow nonlinear ease-in from {midClose:F3} (got {eyes.Closure:F3}).");
        eyes.Advance(0.25);
        Require(eyes.IsOpen, "Reversed Open did not finish cleanly.");
    }

    private async Task CheckOpeningWakeFromBlack()
    {
        var overlay = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay");
        var eyes = overlay.Eyes;
        Require(eyes.Closure == 1f && eyes.IsMoving && !eyes.IsClosing,
            $"Formal startup must begin opening from pure black (closure={eyes.Closure:F3}, moving={eyes.IsMoving}).");
        Require(overlay.Visible && overlay.IsProcessing(),
            "KeeperHealthOverlay must be visible and advancing immediately after opening cover clears.");
        Require(Player.HasControlInput, "Opening eye wake must not block player control release.");

        bool hasGraphics = RenderingServer.GetRenderingDevice() != null;
        if (hasGraphics) await VerifyFirstFrameIsBlack();

        bool sawHold = false, sawSlit = false, sawMid = false;
        int holdFrames = 0;
        await WaitForFrame(() =>
        {
            if (eyes.Closure == 1f)
            {
                holdFrames++;
                sawHold = holdFrames >= 2;
            }
            if (!sawSlit && eyes.Closure is > 0.72f and < 0.93f)
            {
                sawSlit = true;
                if (_capture && hasGraphics) SaveViewportPng("eye-opening-01-slit.png");
            }
            if (!sawMid && eyes.Closure is > 0.25f and < 0.55f)
            {
                sawMid = true;
                if (_capture && hasGraphics) SaveViewportPng("eye-opening-02-mid.png");
            }
            return eyes.IsOpen;
        }, "Opening wake never finished opening the keeper's eyes.");

        Require(sawHold && sawSlit && sawMid,
            $"Opening wake skipped visual stages (holdFrames={holdFrames}, sawSlit={sawSlit}, sawMid={sawMid}).");
        Require(!overlay.Visible && !overlay.IsProcessing(),
            "KeeperHealthOverlay remained visible or processing after opening wake finished.");
        if (_capture && hasGraphics)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            SaveViewportPng("eye-opening-03-open.png");
        }
    }

    private async Task VerifyFirstFrameIsBlack()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        var center = image.GetPixelv(image.GetSize() / 2);
        var corner = image.GetPixel(8, 8);
        Require(center.R <= 0.01f && center.G <= 0.01f && center.B <= 0.01f &&
            corner.R <= 0.01f && corner.G <= 0.01f && corner.B <= 0.01f,
            $"First opening frame was not pure black (center={center}, corner={corner}).");
        if (_capture) SaveImage(image, "eye-opening-00-black.png");
    }

    private async Task CheckPauseInterruptDuringOpening()
    {
        var overlay = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay");
        var menu = Game.GetNode<CanvasLayer>("PatrolBreak");
        overlay.Eyes.OpenFromBlack(0.16f, 1.05f);
        await WaitForFrame(() => overlay.Eyes.Closure < 0.9f, "Simulated opening did not enter slit phase.");

        SendKey(Key.Escape);
        await WaitForFrame(() => menu.Visible && Paused, "Pause menu did not open during eye wake.");
        Require(!overlay.Visible && !overlay.IsProcessing(),
            "Eye overlay remained visible or active while paused.");
        float pausedClosure = overlay.Eyes.Closure;
        for (int i = 0; i < 6; i++) await ToSignal(this, SignalName.ProcessFrame);
        Require(overlay.Eyes.Closure == pausedClosure, "Eye transition advanced while the pause menu was open.");

        SendKey(Key.Escape);
        await WaitForFrame(() => !menu.Visible && !Paused, "Pause menu did not close after eye wake interrupt.");
        Require(overlay.Visible && overlay.IsProcessing(), "Resuming from pause did not restore eye wake.");
        await WaitForFrame(() => overlay.Eyes.IsOpen, "Eye wake did not complete after resuming from pause.");
    }

    private async Task CheckFocusPausePreservesCover()
    {
        var overlay = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay");
        overlay.Eyes.OpenFromBlack(0.16f, 0.8f);
        overlay.SetPresenting(true, paused: true);
        Require(overlay.Visible && !overlay.IsProcessing() && overlay.Eyes.Closure == 1f,
            "Paused presentation during black hold did not freeze the dark cover.");
        for (int i = 0; i < 12; i++) await ToSignal(this, SignalName.ProcessFrame);
        Require(overlay.Eyes.Closure == 1f, "Eye transition advanced while presentation was paused.");

        overlay.SetPresenting(true, paused: false);
        await WaitForFrame(() => overlay.Eyes.IsOpen, "Unpausing presentation did not finish opening the eyes.");
        Require(!overlay.Visible && !overlay.IsProcessing(), "Overlay stayed active after unpaused eye wake finished.");
    }

    private void SaveViewportPng(string fileName)
    {
        using var image = SdrReferenceCapture.Read(Root);
        SaveImage(image, fileName);
    }

    private static void SaveImage(Image image, string fileName)
    {
        string dir = ProjectSettings.GlobalizePath("res://.godot/validation/eye-opening");
        Directory.CreateDirectory(dir);
        Require(image.SavePng(Path.Combine(dir, fileName)) == Error.Ok, $"Failed to save {fileName}.");
    }

    private static void ExpectOutOfRange(Action action, string label)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException($"Expected ArgumentOutOfRangeException for {label}.");
    }

    private static void SendKey(Key key)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
        }
    }

    private async Task WaitForFrame(Func<bool> ready, string failure)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= TimeoutMilliseconds) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }
}
