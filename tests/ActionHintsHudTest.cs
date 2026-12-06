using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ActionHintsHudTest : WatchStartupTest
{
    private const int SettleTicks = 6;
    private const int FadeTicks = 24;
    private const string CaptureDirectory = "res://.godot/action-hints";
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly bool _measureGpu = OS.GetCmdlineUserArgs().Contains("--measure-gpu");

    private UiPresentationHub Presentation => Game.GetNode<UiPresentationHub>("PatrolPresentation");
    private ActionHintsHud Hints => Presentation.ActionHints;

    protected override async Task RunTest()
    {
        try
        {
            if (_measureGpu)
            {
                await MeasureActionHintsGpuBudget();
                GD.Print("PASS ActionHintsHudTest --measure-gpu");
                Quit();
                return;
            }
            CheckBuilderMatrix();
            CheckStandaloneHudLifecycle();
            await CheckPatrolIntegration();
        }
        finally
        {
            UiText.ApplyLanguage(UiText.DefaultLanguage);
            await ClosePatrol();
        }
        GD.Print("PASS ActionHintsHudTest: contextual actions, unobtrusive layout, suppression, device/language/rebinding, and zero idle overhead.");
        Quit();
    }

    private static void CheckBuilderMatrix()
    {
        var rows = new ActionHintEntry[PatrolActionHintsBuilder.MaxEntries];
        ControlBindingRuntime.EnsureActions();
        UiText.ApplyLanguage(UiLanguage.Chinese);

        // 1. Default on-foot: Radio (L) + Lit Lantern (R) + Stow 1/2 + Chest hooks Tab.
        var defaultFoot = new PatrolActionContext(
            Active: true, Posture: PatrolActionPosture.OnFoot, Modal: PatrolActionModal.None,
            ActiveOpticalHand: null, LeftItem: PatrolHeldActionKind.Radio, RightItem: PatrolHeldActionKind.LanternLit,
            LeftCanStow: true, RightCanStow: true, LeftStowed: false, RightStowed: false,
            LeftCanDrop: false, RightCanDrop: false, CanInspectHooks: true,
            HasMultipleInteractions: false, CanTuneBearing: false, YieldBottomRight: false);
        int count = PatrolActionHintsBuilder.Build(defaultFoot, BindingDevice.KeyboardMouse, rows);
        Require(count == 4, $"Expected 4 default on-foot rows, got {count}.");
        RequireRow(rows[0], "发话", "按住 左键");
        RequireRow(rows[1], "熄灯", "右键");
        RequireRow(rows[2], "收起", "1/2");
        RequireRow(rows[3], "胸钩", "按住 Tab");

        // Gamepad device mapping.
        count = PatrolActionHintsBuilder.Build(defaultFoot, BindingDevice.Gamepad, rows);
        Require(count == 4, $"Expected 4 gamepad on-foot rows, got {count}.");
        RequireRow(rows[0], "发话", "按住 LT");
        RequireRow(rows[1], "熄灯", "RT");
        RequireRow(rows[2], "收起", "十字←→");
        RequireRow(rows[3], "胸钩", "按住 返回");

        // 2. Both stowed -> only Draw + Chest hooks.
        var bothStowed = defaultFoot with
        {
            LeftItem = PatrolHeldActionKind.None, RightItem = PatrolHeldActionKind.None,
            LeftStowed = true, RightStowed = true,
        };
        count = PatrolActionHintsBuilder.Build(bothStowed, BindingDevice.KeyboardMouse, rows);
        Require(count == 2, $"Expected 2 rows when stowed, got {count}.");
        RequireRow(rows[0], "取出", "1/2");
        RequireRow(rows[1], "胸钩", "按住 Tab");

        // 3. Raised compass shows bezel wheel + release key.
        var compass = defaultFoot with
        {
            Modal = PatrolActionModal.ViewingCompass, ActiveOpticalHand = KeeperHand.Right,
        };
        count = PatrolActionHintsBuilder.Build(compass, BindingDevice.KeyboardMouse, rows);
        Require(count == 2, $"Expected 2 rows while viewing compass, got {count}.");
        RequireRow(rows[0], "方位圈", "滚轮");
        RequireRow(rows[1], "放下", "松开 右键");

        // 4. Raised telescope shows filter wheel + lower.
        var scope = defaultFoot with
        {
            Modal = PatrolActionModal.ViewingTelescope, ActiveOpticalHand = KeeperHand.Left,
        };
        count = PatrolActionHintsBuilder.Build(scope, BindingDevice.KeyboardMouse, rows);
        Require(count == 2, $"Expected 2 rows while viewing telescope, got {count}.");
        RequireRow(rows[0], "偏振镜", "滚轮");
        RequireRow(rows[1], "收镜", "松开 左键");

        // 5. Interaction stack selecting mode.
        var selecting = defaultFoot with { Modal = PatrolActionModal.SelectingInteraction };
        count = PatrolActionHintsBuilder.Build(selecting, BindingDevice.KeyboardMouse, rows);
        Require(count == 2, $"Expected 2 rows while selecting interaction, got {count}.");
        RequireRow(rows[0], "切换", "滚轮");
        RequireRow(rows[1], "确认", "松开 F");

        // 6. Climbing ladder.
        var climbing = defaultFoot with { Posture = PatrolActionPosture.Climbing };
        count = PatrolActionHintsBuilder.Build(climbing, BindingDevice.KeyboardMouse, rows);
        Require(count == 1, $"Expected 1 ladder row, got {count}.");
        RequireRow(rows[0], "攀爬", "W/S");
        count = PatrolActionHintsBuilder.Build(climbing, BindingDevice.Gamepad, rows);
        Require(count == 1 && rows[0].Key == "左摇杆", $"Unexpected gamepad ladder hint: {rows[0]}.");

        // 7. Swimming surface & diving.
        var surface = defaultFoot with { Posture = PatrolActionPosture.SwimmingSurface };
        count = PatrolActionHintsBuilder.Build(surface, BindingDevice.KeyboardMouse, rows);
        Require(count == 2, $"Expected 2 surface swim rows, got {count}.");
        RequireRow(rows[0], "下潜", "Q");
        RequireRow(rows[1], "快游", "Shift");
        var diving = defaultFoot with { Posture = PatrolActionPosture.SwimmingDiving };
        count = PatrolActionHintsBuilder.Build(diving, BindingDevice.KeyboardMouse, rows);
        Require(count == 3, $"Expected 3 diving rows, got {count}.");
        RequireRow(rows[0], "上浮", "空格");
        RequireRow(rows[1], "下潜", "Q");
        RequireRow(rows[2], "快游", "Shift");

        // 8. Piloting boat with bearing tuning (KB vs Gamepad).
        var piloting = defaultFoot with { Posture = PatrolActionPosture.Piloting, CanTuneBearing = true };
        count = PatrolActionHintsBuilder.Build(piloting, BindingDevice.KeyboardMouse, rows);
        Require(count == 3, $"Expected 3 keyboard piloting rows, got {count}.");
        RequireRow(rows[0], "航行", "WASD");
        RequireRow(rows[1], "驾驶台", "按住 Tab");
        RequireRow(rows[2], "测向", "B");
        count = PatrolActionHintsBuilder.Build(piloting, BindingDevice.Gamepad, rows);
        Require(count == 4, $"Expected 4 gamepad piloting rows, got {count}.");
        RequireRow(rows[0], "航行", "左摇杆");
        RequireRow(rows[3], "离舵", "X");

        // 9. Salvage drop + multi-interaction never squeezes out chest hooks.
        var packed = defaultFoot with
        {
            HasMultipleInteractions = true, RightItem = PatrolHeldActionKind.Treatment, RightCanDrop = true,
        };
        count = PatrolActionHintsBuilder.Build(packed, BindingDevice.KeyboardMouse, rows);
        Require(count == PatrolActionHintsBuilder.MaxEntries, $"Expected capped {PatrolActionHintsBuilder.MaxEntries} rows, got {count}.");
        RequireRow(rows[0], "切换交互", "按住 F");
        RequireRow(rows[3], "放下", "按住 2");
        RequireRow(rows[4], "胸钩", "按住 Tab");

        // 10. Suppressed modals and bottom-right yield.
        foreach (var modal in new[] { PatrolActionModal.InspectingHooks, PatrolActionModal.UsingHelmPanel, PatrolActionModal.CarryingBoatHook })
            Require(PatrolActionHintsBuilder.Build(defaultFoot with { Modal = modal }, BindingDevice.KeyboardMouse, rows) == 0,
                $"Modal {modal} must suppress bottom-right action hints.");
        Require(PatrolActionHintsBuilder.Build(piloting with { YieldBottomRight = true }, BindingDevice.KeyboardMouse, rows) == 0,
            "YieldBottomRight must suppress action hints to avoid overlapping helm notices.");

        // 11. English localization check.
        UiText.ApplyLanguage(UiLanguage.English);
        count = PatrolActionHintsBuilder.Build(piloting, BindingDevice.KeyboardMouse, rows);
        Require(count == 3, $"Expected 3 English piloting rows, got {count}.");
        RequireRow(rows[0], "Drive", "WASD");
        RequireRow(rows[1], "Helm", "Hold Tab");
        RequireRow(rows[2], "Bearing", "B");
        UiText.ApplyLanguage(UiLanguage.Chinese);
    }

    private void CheckStandaloneHudLifecycle()
    {
        var hud = new ActionHintsHud { Size = new Vector2(1280f, 720f), Theme = SeaInkAssets.Theme };
        Root.AddChild(hud);
        try
        {
            Require(!hud.Visible && !hud.IsProcessing(), "Fresh ActionHintsHud must start hidden and idle.");
            var context = new PatrolActionContext(
                Active: true, Posture: PatrolActionPosture.OnFoot, Modal: PatrolActionModal.None,
                ActiveOpticalHand: null, LeftItem: PatrolHeldActionKind.Radio, RightItem: PatrolHeldActionKind.LanternLit,
                LeftCanStow: true, RightCanStow: true, LeftStowed: false, RightStowed: false,
                LeftCanDrop: false, RightCanDrop: false, CanInspectHooks: true,
                HasMultipleInteractions: false, CanTuneBearing: false, YieldBottomRight: false);

            hud.ApplyAppearance(UiPreferences.Defaults with { Motion = false });
            hud.SetContext(context);
            Require(!hud.Visible, "ActionHintsHud must remain hidden when not presenting.");

            hud.SetPresenting(true);
            Require(hud.Visible && hud.VisibleRowCount == 4 && !hud.IsProcessing(),
                "Reduced-motion ActionHintsHud should appear immediately and stop processing.");
            Require(Mathf.IsEqualApprox(hud.VisualOpacity, ActionHintsHud.RestOpacity),
                $"Expected subtle rest opacity {ActionHintsHud.RestOpacity}, got {hud.VisualOpacity}.");

            var container = hud.GetNode<Control>("Hints");
            Require(container.Size.X > 40f && container.Size.Y > 40f, $"Unexpected container size {container.Size}.");
            Require(container.Position.X + container.Size.X <= hud.Size.X &&
                    container.Position.Y + container.Size.Y <= hud.Size.Y &&
                    container.Position.X > hud.Size.X * 0.5f &&
                    container.Position.Y > hud.Size.Y * 0.5f,
                $"ActionHintsHud must sit cleanly inside the bottom-right quadrant: pos={container.Position}, size={container.Size}, view={hud.Size}.");

            // Turning off ShowButtonHints hides immediately and stops processing.
            hud.ApplyAppearance(UiPreferences.Defaults with { ShowButtonHints = false, Motion = false });
            Require(!hud.Visible && hud.VisibleRowCount == 0 && !hud.IsProcessing(),
                "Disabling ShowButtonHints must hide ActionHintsHud.");

            // Re-enabling brings it back.
            hud.ApplyAppearance(UiPreferences.Defaults with { ShowButtonHints = true, Motion = false });
            Require(hud.Visible && hud.VisibleRowCount == 4, "Re-enabling ShowButtonHints must restore ActionHintsHud.");

            // Pausing hides immediately with zero processing.
            hud.SetPresenting(false);
            Require(!hud.Visible && !hud.IsProcessing(), "SetPresenting(false) must hide immediately and stop ticking.");
        }
        finally
        {
            hud.Free();
        }
    }

    private async Task CheckPatrolIntegration()
    {
        if (_capture) PrepareCapture();
        await OpenFromStartup();
        await Ticks(FadeTicks);

        // 1. Default spawn on foot: subtle bottom-right hints visible and settled (not ticking).
        Require(Hints.Visible && Hints.VisibleRowCount == 4, $"Expected 4 live on-foot hints at spawn, got {Hints.VisibleRowCount} (visible={Hints.Visible}).");
        Require(!Hints.IsProcessing(), "Settled ActionHintsHud must stop _Process.");
        Require(Mathf.IsEqualApprox(Hints.VisualOpacity, ActionHintsHud.RestOpacity),
            $"Settled opacity was {Hints.VisualOpacity}, expected {ActionHintsHud.RestOpacity}.");
        RequireRow(Hints.GetVisibleRow(0), "发话", "按住 左键");
        RequireRow(Hints.GetVisibleRow(1), "熄灯", "右键");
        RequireRow(Hints.GetVisibleRow(2), "收起", "1/2");
        RequireRow(Hints.GetVisibleRow(3), "胸钩", "按住 Tab");
        await Capture("on-foot");

        // Steady-state zero allocation check across repeated physics ticks.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++) Player.RefreshActionContext();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated == 0, $"Steady-state RefreshActionContext allocated {allocated} bytes.");

        // 2. Toggle lantern off -> label updates quietly in place without restarting opacity fade.
        var lantern = Player.Hands.GetHeld(KeeperHand.Right) as HurricaneLanternItem;
        Require(lantern != null && lantern.Lit, "Expected lit lantern in right hand at spawn.");
        lantern.RestoreLit(false);
        await Ticks(2);
        RequireRow(Hints.GetVisibleRow(1), "点灯", "右键");
        Require(!Hints.IsProcessing(), "In-place text update must not restart fade animation.");
        lantern.RestoreLit(true);
        await Ticks(2);

        // 3. Chest hook inspection suppresses bottom-right hints, closing restores them.
        Player.OpenChestHooks(fromPad: false);
        await Ticks(FadeTicks);
        Require(!Hints.Visible && !Hints.IsProcessing(), "Inspecting chest hooks must suppress bottom-right hints.");
        Player.CloseChestHooks();
        await Ticks(FadeTicks);
        Require(Hints.Visible && Hints.VisibleRowCount == 4, "Closing chest hooks must restore bottom-right hints.");

        // 4. Pause menu immediately hides action hints.
        TapKey(Key.Escape);
        await Ticks(SettleTicks);
        Require(!Hints.Visible && !Hints.IsProcessing(), "Pause menu must hide bottom-right action hints immediately.");
        TapKey(Key.Escape);
        await Ticks(FadeTicks);
        Require(Hints.Visible && Hints.VisibleRowCount == 4, "Resuming patrol must restore bottom-right action hints.");

        // 5. Piloting boat shows concise helm controls, and opening helm panel suppresses them.
        var boat = Game.Voyage.Boat;
        Player.TakeHelm(boat.Seat, boat.Seat.GlobalRotation.Y, 0f);
        await Ticks(FadeTicks);
        Require(Hints.Visible && Hints.VisibleRowCount == 3, $"Expected 3 helm action hints, got {Hints.VisibleRowCount}.");
        RequireRow(Hints.GetVisibleRow(0), "航行", "WASD");
        RequireRow(Hints.GetVisibleRow(1), "驾驶台", "按住 Tab");
        RequireRow(Hints.GetVisibleRow(2), "测向", "B");
        await Capture("piloting");

        Player.OpenHelmPanel(usesPad: false);
        await Ticks(FadeTicks);
        Require(!Hints.Visible, "Using helm panel must suppress bottom-right hints so VoyagePrompts does not overlap.");
        Player.CloseHelmPanel();
        await Ticks(FadeTicks);
        Require(Hints.Visible && Hints.VisibleRowCount == 3, "Closing helm panel must restore piloting hints.");

        // 6. Language switch updates hints live.
        UiText.ApplyLanguage(UiLanguage.English);
        await Ticks(2);
        RequireRow(Hints.GetVisibleRow(0), "Drive", "WASD");
        RequireRow(Hints.GetVisibleRow(1), "Helm", "Hold Tab");
        RequireRow(Hints.GetVisibleRow(2), "Bearing", "B");
        UiText.ApplyLanguage(UiLanguage.Chinese);
        await Ticks(2);
    }

    private void PrepareCapture()
    {
        Require(DisplayServer.GetName() != "headless" && RenderingServer.GetRenderingDevice() != null,
            "--capture requires graphical Forward+ rendering.");
        DisplayServer.WindowRequestHdrOutput(false);
        var status = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(CaptureDirectory));
        Require(status == Error.Ok, $"Cannot create {CaptureDirectory}: {status}.");
    }

    private async Task Capture(string name)
    {
        if (!_capture) return;
        var health = Game.GetNodeOrNull<KeeperHealthOverlay>("KeeperHealthOverlay");
        for (int i = 0; i < 180 && health is { Eyes.IsOpen: false }; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        for (int i = 0; i < 12; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        string path = $"{CaptureDirectory}/{name}.png";
        var status = image.SavePng(path);
        Require(status == Error.Ok, $"Failed to save {path}: {status}.");
        GD.Print($"Captured action hints screenshot at {path}.");
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void TapKey(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
        Input.FlushBufferedEvents();
    }

    private async Task MeasureActionHintsGpuBudget()
    {
        const int pairs = 4, samplesPerBlock = 72, warmup = 36;
        const double budgetMs = 0.15;
        var raster = new Vector2I(1920, 1080);
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12" &&
            RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && RenderingServer.GetRenderingDevice() != null,
            "GPU measurement requires D3D12 Forward+.");
        Root.Disable3D = true;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Root.HdrOutputRequested = false;
        Root.Size = raster;
        Engine.MaxFps = 0;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

        var view = new SubViewport
        {
            Size = raster, Size2DOverride = Root.ContentScaleSize, Size2DOverrideStretch = true,
            UseHdr2D = true, Disable3D = true, GuiDisableInput = true, Msaa3D = Root.Msaa3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        Root.AddChild(view);
        var hub = new UiPresentationHub();
        view.AddChild(hub);
        hub.Apply(UiPreferences.Defaults with { Motion = false });
        var context = new PatrolActionContext(
            Active: true, Posture: PatrolActionPosture.OnFoot, Modal: PatrolActionModal.None,
            ActiveOpticalHand: null, LeftItem: PatrolHeldActionKind.Radio, RightItem: PatrolHeldActionKind.LanternLit,
            LeftCanStow: true, RightCanStow: true, LeftStowed: false, RightStowed: false,
            LeftCanDrop: false, RightCanDrop: false, CanInspectHooks: true,
            HasMultipleInteractions: false, CanTuneBearing: false, YieldBottomRight: false);
        var rid = view.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);

        var aSamples = new double[pairs][];
        var bSamples = new double[pairs][];
        int maxIdleDraws = 0, minActiveDraws = int.MaxValue, maxActiveDraws = 0;
        try
        {
            for (int pair = 0; pair < pairs; pair++)
            {
                bool activeFirst = pair % 2 == 1;
                for (int step = 0; step < 2; step++)
                {
                    bool active = activeFirst ? step == 0 : step == 1;
                    hub.SetPresenting(active);
                    hub.ChangeActionContext(active ? context : default);
                    for (int w = 0; w < warmup; w++)
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Require(!hub.ActionHints.IsProcessing(), "Settled ActionHintsHud must not tick.");
                    var block = new double[samplesPerBlock];
                    for (int i = 0; i < samplesPerBlock; i++)
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        block[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
                        int draws = view.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame);
                        if (active)
                        {
                            minActiveDraws = Math.Min(minActiveDraws, draws);
                            maxActiveDraws = Math.Max(maxActiveDraws, draws);
                        }
                        else maxIdleDraws = Math.Max(maxIdleDraws, draws);
                    }
                    if (active) bSamples[pair] = block;
                    else aSamples[pair] = block;
                }
            }
        }
        finally { view.Free(); }

        Require(maxIdleDraws == 0 && minActiveDraws > 0,
            $"Unexpected Canvas draws: idle max={maxIdleDraws}, active={minActiveDraws}-{maxActiveDraws}.");
        double[] deltas = aSamples.Zip(bSamples, (a, b) => Percentile(b, 0.95) - Percentile(a, 0.95)).ToArray();
        double p50Delta = Percentile(deltas, 0.50);
        var aAll = aSamples.SelectMany(x => x).ToArray();
        var bAll = bSamples.SelectMany(x => x).ToArray();
        GD.Print($"ActionHintsHud GPU 1920x1080 HDR2D 2xMSAA ({RenderingServer.GetVideoAdapterName()}): " +
            $"A(P50/P95/P99)={Percentile(aAll, 0.5):F4}/{Percentile(aAll, 0.95):F4}/{Percentile(aAll, 0.99):F4} ms, " +
            $"B(P50/P95/P99)={Percentile(bAll, 0.5):F4}/{Percentile(bAll, 0.95):F4}/{Percentile(bAll, 0.99):F4} ms, " +
            $"paired P95 delta={p50Delta:F4} ms (budget {budgetMs:F2} ms), " +
            $"draws A=0-{maxIdleDraws} B={minActiveDraws}-{maxActiveDraws}.");
        Require(p50Delta <= budgetMs, $"ActionHintsHud GPU delta {p50Delta:F4} ms exceeded {budgetMs:F2} ms.");
    }

    private static double Percentile(double[] values, double fraction)
    {
        var sorted = values.Order().ToArray();
        double index = (sorted.Length - 1) * fraction;
        int floor = (int)index;
        return sorted[floor] + (sorted[(int)Math.Ceiling(index)] - sorted[floor]) * (index - floor);
    }

    private static void RequireRow(ActionHintEntry actual, string expectedAction, string expectedKey) =>
        Require(actual.Action == expectedAction && actual.Key == expectedKey,
            $"Expected row ({expectedAction}, {expectedKey}), got ({actual.Action}, {actual.Key}).");
}
