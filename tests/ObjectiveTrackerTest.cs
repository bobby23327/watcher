#nullable enable
using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class ObjectiveTrackerTest : AsyncSceneTest
{
    private const float StepSeconds = 1f / 60f;
    private static readonly Vector2I CaptureSize = new(1920, 1080);

    protected override async Task RunTest()
    {
        CheckCatalogAndPlaceholders();
        await CheckTrackerStateMachine();
        await CheckZeroAllocationAndIdleDraws();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0 && RenderingServer.GetRenderingDevice() != null)
            await CaptureVisualProofs();
        GD.Print("PASS ObjectiveTrackerTest, CSV catalog, commercial transitions, reduced motion, zero-alloc hot path.");
        Quit();
    }

    private static void CheckCatalogAndPlaceholders()
    {
        var catalog = NarrativeCatalogLoader.ReloadObjectivesForTests();
        string[] phases =
        [
            nameof(EvacuationPhase.OffshoreEscape),
            nameof(EvacuationPhase.WakeLanternLever),
            nameof(EvacuationPhase.WakeHarbourDiesel),
            nameof(EvacuationPhase.RetrieveCores),
            nameof(EvacuationPhase.RaceToWatch),
            nameof(EvacuationPhase.BlackoutBypass),
            nameof(EvacuationPhase.OverloadBroadcast),
        ];
        Require(catalog.ByPhase.Count == phases.Length, $"Expected {phases.Length} campaign objective phases, got {catalog.ByPhase.Count}.");
        foreach (string phase in phases)
        {
            var group = catalog.RequirePhase(phase);
            Require(!string.IsNullOrWhiteSpace(group.Primary.ZhCn) && !string.IsNullOrWhiteSpace(group.Primary.En),
                $"Phase '{phase}' objective has blank copy.");
        }
        var act2 = catalog.RequirePhase(nameof(EvacuationPhase.RetrieveCores));
        Require(act2.SubSteps.Length == 3, $"Expected 3 Act 2 island sub-steps, got {act2.SubSteps.Length}.");

        string kb = EvacuationSideHints.FormatControls("长按 {interact} 上传", BindingDevice.KeyboardMouse);
        string pad = EvacuationSideHints.FormatControls("Hold {interact} to upload", BindingDevice.Gamepad);
        Require(kb.IndexOf('{') < 0 && pad.IndexOf('{') < 0 && !string.IsNullOrWhiteSpace(kb) && !string.IsNullOrWhiteSpace(pad),
            $"Control placeholder formatting failed: kb='{kb}', pad='{pad}'.");
    }

    private async Task CheckTrackerStateMachine()
    {
        var hud = new ObjectiveTrackerHud { Name = "ObjectiveTrackerTestHud", Theme = InkUiTheme.BaseTheme };
        Root.AddChild(hud);
        hud.ApplyAppearance(UiPreferences.Defaults);
        await ToSignal(this, SignalName.ProcessFrame);

        Require(!hud.Visible && !hud.IsProcessing() && hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden && !hud.HasObjective,
            "Fresh ObjectiveTrackerHud must start hidden and idle.");

        // 1. Cold enter -> active -> idle dim -> settled.
        var act0 = ObjectiveView.Single("return_harbour", "我得赶在风暴前驶回守望台内港");
        hud.ShowObjective(act0, completePrevious: false);
        Require(hud.Visible && hud.IsProcessing() && hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Entering,
            $"Expected Entering on cold show, got phase={hud.CurrentPhase}, visible={hud.Visible}.");
        StepHud(hud, ObjectiveTrackerHud.EnterDurationSeconds + 0.02f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Active && Mathf.IsEqualApprox(hud.VisualOpacity, 1f),
            $"Expected bright Active after enter, got phase={hud.CurrentPhase}, opacity={hud.VisualOpacity:F3}.");
        StepHud(hud, ObjectiveTrackerHud.ActiveBrightSeconds + ObjectiveTrackerHud.DimTransitionSeconds + 0.05f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled && !hud.IsProcessing() &&
            Mathf.IsEqualApprox(hud.VisualOpacity, ObjectiveTrackerHud.IdleOpacity),
            $"Expected Settled at idle opacity without processing, got phase={hud.CurrentPhase}, proc={hud.IsProcessing()}, alpha={hud.VisualOpacity:F3}.");

        // 2. Blocked pulse wakes Settled -> Active -> Settled.
        hud.PulseCurrent();
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Active && hud.IsProcessing(),
            "PulseCurrent must wake a settled objective back to Active.");
        StepHud(hud, ObjectiveTrackerHud.ActiveBrightSeconds + ObjectiveTrackerHud.DimTransitionSeconds + 0.05f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled && !hud.IsProcessing(),
            "Pulsed objective did not return to Settled.");

        // 3. Complete previous -> strikethrough -> hold -> exit -> enter next (and rapid coalesce).
        var act1a = ObjectiveView.Single("lantern_clutch", "我得上三层灯室，合上主灯离合");
        var act1b = ObjectiveView.Single("start_diesel", "我得回码头机房启动柴油机");
        hud.ShowObjective(act1a, completePrevious: true);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Completing && hud.CurrentObjectiveId == act0.Id && !hud.IsFinishingClear,
            "Transitioning with completePrevious must keep old objective in Completing.");
        StepHud(hud, ObjectiveTrackerHud.StrikeDurationSeconds * 0.5f);
        Require(hud.PrimaryStrikeProgress is > 0.2f and < 0.99f,
            $"Expected partial strike progress mid-animation, got {hud.PrimaryStrikeProgress:F3}.");
        // Coalesce another update mid-completion.
        hud.ShowObjective(act1b, completePrevious: true);
        StepHud(hud, ObjectiveTrackerHud.StrikeDurationSeconds + ObjectiveTrackerHud.CompleteHoldSeconds + 0.02f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Exiting,
            $"Expected Exiting after completion hold, got {hud.CurrentPhase}.");
        StepHud(hud, ObjectiveTrackerHud.ExitDurationSeconds + 0.02f);
        Require(hud.CurrentObjectiveId == act1b.Id && hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Entering,
            $"Expected coalesced objective '{act1b.Id}' entering, got '{hud.CurrentObjectiveId}' ({hud.CurrentPhase}).");
        StepHud(hud, ObjectiveTrackerHud.EnterDurationSeconds + 0.02f);

        // 4. CompleteAndClear (Act 1 diesel / Act 4 epilogue) sets IsFinishingClear and hides cleanly.
        hud.CompleteAndClear();
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Completing && hud.IsFinishingClear,
            "CompleteAndClear must report IsFinishingClear while animating out.");
        StepHud(hud, ObjectiveTrackerHud.StrikeDurationSeconds + ObjectiveTrackerHud.CompleteHoldSeconds + ObjectiveTrackerHud.ExitDurationSeconds + 0.1f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden && !hud.Visible && !hud.IsProcessing() && !hud.IsFinishingClear,
            $"CompleteAndClear did not finish to Hidden idle (phase={hud.CurrentPhase}, vis={hud.Visible}, proc={hud.IsProcessing()}).");

        // 5. Act 2 multi-item objective + individual sub-item strikethrough + live language refresh.
        var act2Start = new ObjectiveView("retrieve_cores", "我得出海取回三座离岛的气候数据",
        [
            new("core_legacy", "旧双岛（LEGACY）· 风场数据", false),
            new("core_kittiwake", "基蒂韦克（KITTIWAKE）· 气压数据", false),
            new("core_spit", "浅潮沙嘴（SPIT）· 潮涌数据", false),
        ]);
        hud.ShowObjective(act2Start, completePrevious: false);
        StepHud(hud, ObjectiveTrackerHud.EnterDurationSeconds + ObjectiveTrackerHud.ActiveBrightSeconds + ObjectiveTrackerHud.DimTransitionSeconds + 0.05f);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled, "Act 2 did not settle.");

        var act2OneDone = act2Start with
        {
            SubItems =
            [
                new("core_legacy", "旧双岛（LEGACY）· 风场数据", false),
                new("core_kittiwake", "基蒂韦克（KITTIWAKE）· 气压数据", false),
                new("core_spit", "浅潮沙嘴（SPIT）· 潮涌数据", true),
            ],
        };
        hud.ShowObjective(act2OneDone, completePrevious: false);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Active && hud.IsProcessing(),
            "Completing a sub-item must wake tracker to Active.");
        StepHud(hud, ObjectiveTrackerHud.StrikeDurationSeconds + 0.02f);
        Require(Mathf.IsEqualApprox(hud.GetSubItemStrikeProgress("core_spit"), 1f) &&
            hud.GetSubItemStrikeProgress("core_legacy") == 0f && hud.GetSubItemStrikeProgress("core_kittiwake") == 0f,
            "Only completed sub-item core_spit may be struck through.");
        var spitLabel = hud.GetNode<Label>("Objective/SubItem3");
        Require(spitLabel.SelfModulate.A < 0.65f, $"Completed sub-item label must dim, got alpha={spitLabel.SelfModulate.A:F2}.");

        // Live language switch preserves completion state.
        var act2En = new ObjectiveView("retrieve_cores", "I need to retrieve the three offshore climate logs",
        [
            new("core_legacy", "Legacy (LEGACY) · Wind log", false),
            new("core_kittiwake", "Kittiwake (KITTIWAKE) · Barograph log", false),
            new("core_spit", "Spit Shoal (SPIT) · Tide log", true),
        ]);
        hud.RefreshText(act2En);
        Require(hud.GetNode<Label>("Objective/Primary").Text == act2En.Text &&
            Mathf.IsEqualApprox(hud.GetSubItemStrikeProgress("core_spit"), 1f),
            "RefreshText must update copy in place without losing sub-item strike progress.");

        // 6. Pause hide & resume preserves state; SetObjectiveImmediate snaps silently without processing.
        hud.SetPresenting(false);
        Require(!hud.Visible && !hud.IsProcessing(), "Paused ObjectiveTrackerHud must hide and stop processing.");
        hud.SetPresenting(true);
        Require(hud.Visible && hud.CurrentObjectiveId == "retrieve_cores", "Resuming ObjectiveTrackerHud lost active objective.");

        hud.SetObjectiveImmediate(act2OneDone);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled && !hud.IsProcessing() &&
            Mathf.IsEqualApprox(hud.GetSubItemStrikeProgress("core_spit"), 1f) &&
            hud.GetSubItemStrikeProgress("core_legacy") == 0f && spitLabel.SelfModulate.A < 0.65f,
            "SetObjectiveImmediate must snap directly to Settled with completed sub-items struck and dimmed.");

        // 7. ReducedMotion degrades cleanly without motion or lingering _Process.
        hud.ApplyAppearance(UiPreferences.Defaults with { ReducedMotion = true });
        var act3 = ObjectiveView.Single("race_home", "我得立刻返航回守望台上传数据");
        hud.ShowObjective(act3, completePrevious: true);
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Completing && Mathf.IsEqualApprox(hud.PrimaryStrikeProgress, 1f),
            "ReducedMotion completion must snap to full strike without animated sweep.");
        StepHud(hud, 0.40f);
        Require(hud.CurrentObjectiveId == act3.Id && hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled && !hud.IsProcessing(),
            $"ReducedMotion transition must settle immediately into next objective, got id='{hud.CurrentObjectiveId}', phase={hud.CurrentPhase}, proc={hud.IsProcessing()}.");
        hud.CompleteAndClear();
        Require(hud.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden && !hud.Visible && !hud.IsProcessing(),
            "ReducedMotion CompleteAndClear must hide immediately.");

        hud.Free();
    }

    private async Task CheckZeroAllocationAndIdleDraws()
    {
        var hud = new ObjectiveTrackerHud { Name = "ObjectiveAllocHud", Theme = InkUiTheme.BaseTheme };
        Root.AddChild(hud);
        hud.ApplyAppearance(UiPreferences.Defaults);
        await ToSignal(this, SignalName.ProcessFrame);

        var act2 = new ObjectiveView("retrieve_cores", "我得出海取回三座离岛的气候数据",
        [
            new("core_legacy", "旧双岛（LEGACY）· 风场数据", false),
            new("core_kittiwake", "基蒂韦克（KITTIWAKE）· 气压数据", true),
            new("core_spit", "浅潮沙嘴（SPIT）· 潮涌数据", false),
        ]);
        var act3 = ObjectiveView.Single("race_home", "我得立刻返航回守望台上传数据");
        hud.ShowObjective(act2, completePrevious: false);
        StepHud(hud, 0.2f);
        hud.ShowObjective(act3, completePrevious: true);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) hud._Process(StepSeconds);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated == 0, $"ObjectiveTrackerHud._Process allocated {allocated} managed bytes across 120 animated frames.");

        hud.ResetImmediate();
        Require(!hud.Visible && !hud.IsProcessing(), "ResetImmediate must leave HUD hidden and idle.");
        hud.Free();
    }

    private async Task CaptureVisualProofs()
    {
        var viewport = new SubViewport
        {
            Size = CaptureSize, Size2DOverride = CaptureSize, Size2DOverrideStretch = true,
            UseHdr2D = true, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        Root.AddChild(viewport);
        var backdrop = new ColorRect { Color = new Color(0.08f, 0.13f, 0.17f, 1f) };
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        viewport.AddChild(backdrop);
        // Add a bright sea-foam swatch behind the top-left to prove outline/shadow legibility against both dark and light backgrounds.
        var foamSwatch = new ColorRect { Color = new Color(0.76f, 0.81f, 0.80f, 1f), Position = new(240f, 24f), Size = new(220f, 160f) };
        backdrop.AddChild(foamSwatch);

        var hud = new ObjectiveTrackerHud { Name = "CaptureObjectiveHud", Theme = InkUiTheme.BaseTheme };
        viewport.AddChild(hud);
        hud.ApplyAppearance(UiPreferences.Defaults);
        hud.SetPresenting(true);
        await DrawFrames(4);

        string outDir = ProjectSettings.GlobalizePath("res://.godot/validation/objective-captures");
        Directory.CreateDirectory(outDir);

        hud.ShowObjective(ObjectiveView.Single("return_harbour", "我得赶在风暴前驶回守望台内港"), completePrevious: false);
        StepHud(hud, ObjectiveTrackerHud.EnterDurationSeconds + 0.05f);
        await SaveViewportCrop(viewport, Path.Combine(outDir, "objective-01-active.png"));

        var act2 = new ObjectiveView("retrieve_cores", "我得出海取回三座离岛的气候数据",
        [
            new("core_legacy", "旧双岛（LEGACY）· 风场数据", false),
            new("core_kittiwake", "基蒂韦克（KITTIWAKE）· 气压数据", true),
            new("core_spit", "浅潮沙嘴（SPIT）· 潮涌数据", false),
        ]);
        hud.SetObjectiveImmediate(act2);
        hud.PulseCurrent();
        StepHud(hud, ObjectiveTrackerHud.PulseDurationSeconds * 0.5f);
        await SaveViewportCrop(viewport, Path.Combine(outDir, "objective-02-act2-subitems.png"));

        hud.ShowObjective(ObjectiveView.Single("race_home", "我得立刻返航回守望台上传数据"), completePrevious: true);
        StepHud(hud, ObjectiveTrackerHud.StrikeDurationSeconds + 0.05f);
        await SaveViewportCrop(viewport, Path.Combine(outDir, "objective-03-completing-strike.png"));

        await MeasureAct2GpuCost(viewport, backdrop, hud, act2);
        viewport.Free();
    }

    private async Task MeasureAct2GpuCost(SubViewport viewport, ColorRect backdrop, ObjectiveTrackerHud hud, ObjectiveView act2)
    {
        backdrop.Hide();
        RenderingServer.ViewportSetMeasureRenderTime(viewport.GetViewportRid(), true);
        var idle = await SampleGpuBlock(viewport, hud, active: false, act2);
        var active = await SampleGpuBlock(viewport, hud, active: true, act2);
        Require(idle.MaxDraws == 0 && active.MinDraws > 0,
            $"Unexpected ObjectiveTrackerHud Canvas draws: idle={idle.MinDraws}-{idle.MaxDraws}, active={active.MinDraws}-{active.MaxDraws}.");
        double delta = active.P95 - idle.P95;
        GD.Print($"ObjectiveTrackerHud 1080p HDR2D Act2 (1+3 sub-items): idle P95={idle.P95:F4}ms ({idle.MinDraws}-{idle.MaxDraws} draws), " +
            $"active P95={active.P95:F4}ms ({active.MinDraws}-{active.MaxDraws} draws), delta={delta:F4}ms.");
        Require(delta <= 0.25, $"ObjectiveTrackerHud GPU delta {delta:F4}ms exceeded 0.25ms budget.");
    }

    private async Task<(double P95, int MinDraws, int MaxDraws)> SampleGpuBlock(SubViewport viewport, ObjectiveTrackerHud hud, bool active, ObjectiveView act2)
    {
        if (active) hud.SetObjectiveImmediate(act2);
        else hud.ResetImmediate();
        await DrawFrames(24);
        var rid = viewport.GetViewportRid();
        var samples = new double[64];
        int minDraws = int.MaxValue, maxDraws = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            await DrawFrames(1);
            samples[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
            int draws = viewport.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame);
            minDraws = Math.Min(minDraws, draws);
            maxDraws = Math.Max(maxDraws, draws);
        }
        Array.Sort(samples);
        return (samples[(int)(samples.Length * 0.95)], minDraws, maxDraws);
    }

    private async Task SaveViewportCrop(SubViewport viewport, string path)
    {
        await DrawFrames(4);
        using var full = viewport.GetTexture().GetImage();
        using var crop = full.GetRegion(new Rect2I(0, 0, 640, 260));
        Require(crop.SavePng(path) == Error.Ok, $"Failed to save capture '{path}'.");
    }

    private async Task DrawFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void StepHud(ObjectiveTrackerHud hud, float totalSeconds)
    {
        for (float elapsed = 0f; elapsed < totalSeconds; elapsed += StepSeconds)
            hud._Process(Mathf.Min(StepSeconds, totalSeconds - elapsed));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
