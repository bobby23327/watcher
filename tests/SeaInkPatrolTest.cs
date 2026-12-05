using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class SeaInkPatrolTest : WatchStartupTest
{
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromMinutes(3);
    private CanvasLayer Menu => Game.GetNode<CanvasLayer>("PatrolBreak");
    private StationReceiverInteraction Receiver => Game.GetNode<StationReceiverInteraction>("StationReceiver");
    private WatchLogbook Book => Game.GetNode<WatchLogbook>("PatrolPresentation/WatchLogbook");

    protected override async Task RunTest()
    {
        Root.HdrOutputRequested = false;
        try
        {
            await OpenFromStartup();
            CheckIdlePresentation();
            if (OS.GetCmdlineUserArgs().Contains("--storm-night")) await CheckStormNightPause();
            else await VerifyPatrol();
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task VerifyPatrol()
    {
        await ReadPauseScene();
        await ListenAndRecord();
        await ReadLogbook();
        GD.Print("Sea Ink F5 pause, equipment radio focus, complete recording, and logbook passed.");
    }

    private async Task CheckStormNightPause()
    {
        Require(Station.SetWeather(WatchStation.SeaState.Squall) == Error.Ok && Station.Clock.SetHour(23.0) == Error.Ok,
            "The fixture could not stage a night squall.");
        var optics = Game.GetNode<PatrolStormOptics>("Storm/Optics");
        await WaitFor(() => optics.Visible, "Rain optics did not build up at the quay.", StreamTimeout);
        Press(Key.Escape);
        Require(Paused && optics.Visible && !Menu.Visible, "The last world frame lost rain or exposed the menu before capture.");
        await WaitFor(() => Menu.Visible, "The storm pause frame did not latch.");
        Require(Root.Disable3D, "The root 3D draw was left active behind the storm pause.");
        await Capture("sea-ink-storm-night");
        await CheckStormRecoveryPrompt();
        Press(Key.Escape);
        Require(!Paused && !Root.Disable3D, "Leaving the storm pause did not restore the patrol.");
        GD.Print("Sea Ink F5 night squall kept the rain optics through capture and resumed the patrol.");
    }

    private async Task CheckStormRecoveryPrompt()
    {
        var recover = Game.GetNode<Button>("%RecoverVoyage");
        recover.EmitSignal(BaseButton.SignalName.Pressed);
        var prompt = LiquidPromptTestInput.Find(Game);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.ReturnToBerth);
        Require(Paused && Root.Disable3D && Menu.Visible, "The recovery prompt disturbed the captured storm backdrop.");
        await Capture("liquid-prompt-storm-night");
        Press(Key.Escape);
        Require(prompt.Kind == null && Menu.Visible && recover.HasFocus(),
            "Closing storm recovery did not return to the paused menu.");
    }

    private void CheckIdlePresentation()
    {
        var presentation = Game.GetNode<UiPresentationHub>("PatrolPresentation");
        Require(presentation.GetNodeOrNull<WatchLogbook>("WatchLogbook") == null,
            "The hidden logbook should be assembled when the player opens it.");
        for (int frame = 0; frame < 64; frame++) SampleInterface(presentation, frame);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 256; frame++) SampleInterface(presentation, frame);
        long allocation = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocation == 0, $"Idle wind and voltage updates allocated {allocation} bytes.");
    }

    private static void SampleInterface(UiPresentationHub presentation, int frame)
    {
        float strength = (frame % 16) / 16f;
        presentation.SetWind(new Vector2(strength, 0.1f), strength);
        presentation.SetVoltageSag(strength);
    }

    private async Task ReadPauseScene()
    {
        Press(Key.Escape);
        await WaitFor(() => Menu.Visible, "The pause menu did not present after capture.");
        Require(Root.Disable3D && Paused, "The paused player still had an active 3D pass.");
        await Capture("sea-ink-pause");
        Game.GetNode<Button>("%Settings").EmitSignal(Button.SignalName.Pressed);
        var settings = Game.GetNode<SettingsPanel>("SettingsPanel");
        Require(settings.Visible && Root.Disable3D, "The settings panel lost its pause backdrop.");
        await WaitFor(() => Station.Beacon != null, "The paused preview did not stream in the summit.", StreamTimeout);
        await Capture("sea-ink-settings");
        if (OS.GetCmdlineUserArgs().Contains("--measure-preview")) await MeasurePreview(settings);
        EditInkOpacity(settings);
        settings.Cancel();
        Press(Key.Escape);
        Require(!Root.Disable3D && !Paused, "Resuming did not return the world viewport to patrol.");
    }

    private async Task MeasurePreview(SettingsPanel settings)
    {
        const int refreshes = 8, budgetedFrames = 8, readbackFrames = 6;
        var preview = settings.GetNode<LighthousePreview>("%PreviewViewport");
        await WaitFor(() => Station.SummitPreviewReady && preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "The initial preview draw did not settle.", StreamTimeout);
        var device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("Preview timing needs Forward+.");
        var rid = preview.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        var timings = new ViewportGpuTimestamps(device, rid);
        for (int i = 0; i < refreshes; i++)
        {
            preview.RefreshQuality(sceneQualityChanged: true);
            for (int frame = 0; frame < budgetedFrames + readbackFrames; frame++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                timings.Poll();
            }
            Require(preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
                "The lighthouse preview remained active after a quality refresh.");
        }
        var stamps = timings.Read(refreshes * budgetedFrames);
        GD.Print($"Lighthouse 3D preview {preview.Size}, {stamps.Length} GPU samples, P50/P95/P99 {ViewportGpuTimestamps.Describe(stamps)} ms.");
    }

    private static void EditInkOpacity(SettingsPanel settings)
    {
        settings.SelectPage(SettingsPanel.Page.Accessibility);
        var opacity = settings.GetPage<AccessibilitySettingsPage>(SettingsPanel.Page.Accessibility)
            .GetNode<HSlider>("%InkOpacity");
        opacity.Value = opacity.MaxValue;
        Require(settings.PresentationPreferences.InkOpacity == UiPreferences.MaxInkOpacity,
            "The presented ink opacity did not accept the maximum settings value.");
        opacity.Value = opacity.MinValue;
        Require(settings.PresentationPreferences.InkOpacity == UiPreferences.MinInkOpacity,
            "The presented ink opacity did not accept the minimum settings value.");
    }

    private async Task ListenAndRecord()
    {
        Station.RequestFacility(StationRadio.ReceiverPath);
        Node3D device = null;
        await WaitFor(() => (device = Station.GetNodeOrNull<Node3D>(StationRadio.ReceiverPath)) != null,
            "The 04 watch room receiver never streamed in.", StreamTimeout);
        var room = device.GetParent().GetParent<Node3D>();
        var stand = device.GlobalPosition + device.GlobalBasis.Z * 0.95f;
        stand.Y = room.GlobalPosition.Y + Player.PostureHeight + 0.06f;
        Player.PlaceEye(stand);
        await AimAt(device.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.ListenRadio,
            $"Looking at the physical receiver did not offer a radio check (receiver: {device.GlobalPosition}, eye: {Player.Lens.GlobalPosition}).");
        await OperateReceiver();
        await WaitFor(() => Receiver.IsListening, "The selected receiver did not start the voice clip.");
        var story = Game.GetNode<NarrativeOverlay>("PatrolPresentation/Narrative");
        await WaitFor(() => story.Visible, "The actual voice clip did not present its timed subtitle.");
        await Capture("sea-ink-radio", frames: 1);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.RecordRadio,
            "Listening to the complete transmission did not offer confirmation.");
        await OperateReceiver();
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.ListenRadio,
            "Confirming did not publish the investigation fact and restore the listen action.");
        Require(story.Visible, "Confirming the call sign did not present an investigation note.");
    }

    private async Task ReadLogbook()
    {
        Press(Key.Escape);
        await WaitFor(() => Menu.Visible, "The logbook pause menu never became ready.");
        Game.GetNode<Button>("%Logbook").EmitSignal(Button.SignalName.Pressed);
        Require(Book.Visible && Paused && Root.Disable3D, "The logbook did not use the paused world.");
        var listing = Book.FindChildren("*", "Button", true, false);
        Button fact = null;
        foreach (Button button in listing)
            if (button.IsVisibleInTree() && button.AccessibilityName.Contains("第七海事岸台", StringComparison.Ordinal)) fact = button;
        Require(fact != null, "The recorded station was absent from the logbook.");
        fact.EmitSignal(Button.SignalName.Pressed);
        await Capture("sea-ink-station-no-7");
        Press(Key.Escape);
        Press(Key.Escape);
        Require(Menu.Visible && Game.GetNode<Button>("%Logbook").HasFocus(), "Closing the book did not restore menu focus.");
        Require(Game.Voyage.SaveNow(), "The logged callsign could not be saved through the voyage.");
        Require(FileAccess.GetFileAsString(SavePath).Contains("station-07.callsign", StringComparison.Ordinal),
            "The saved voyage did not include the confirmed callsign.");
    }

    private async Task Capture(string name, int frames = 24)
    {
        if (RenderingServer.GetRenderingDevice() == null || Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") < 0) return;
        for (int i = 0; i < frames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        var result = image.SavePng($"res://.godot/{name}.png");
        Require(result == Error.Ok, $"Failed to save {name}: {result}.");
    }

    private static void Press(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Pressed = false });
        Input.FlushBufferedEvents();
    }

    private async Task OperateReceiver()
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.E, Pressed = true });
        Input.FlushBufferedEvents();
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.E, Pressed = false });
        Input.FlushBufferedEvents();
    }

    private async Task WaitFor(Func<bool> ready, string failure, TimeSpan? timeout = null)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (elapsed.Elapsed > (timeout ?? EventTimeout)) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }
}
