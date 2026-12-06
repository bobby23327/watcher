using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class LiquidModalTest : AsyncSceneTest
{
    private const string Showcase = "res://game/ui/liquid_modal/LiquidModalShowcase.tscn";
    private const string DefaultEvidence = "res://.godot/liquid-modal-qa";
    private LiquidModalShowcase _showcase;
    private InkModalController _modal;

    protected override async Task RunTest()
    {
        VerifyConfigAndCurves();
        using var scene = GD.Load<PackedScene>(Showcase);
        _showcase = scene.Instantiate<LiquidModalShowcase>();
        Root.AddChild(_showcase);
        _modal = _showcase.Modal;
        _modal.SetProcess(false);
        VerifyLifecycleAndBurst();
        VerifyAllocation();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--benchmark") >= 0) await MeasureFrames();
            else await RecordVisuals();
        }
        _showcase.Free();
        await VerifyProductionPrompt();
        await VerifyDualNotificationChannels();
        GD.Print("PASS LiquidModalTest: easeOutQuart/easeInQuart, max reach, burst, themes, reversals, dormant zero-alloc");
        Quit();
    }

    private static void VerifyConfigAndCurves()
    {
        var cfg = InkModalConfig.ModalDefault;
        Require(Mathf.IsEqualApprox(cfg.OpenDuration, 1.35f), "OpenDuration must default to 1.35s.");
        Require(Mathf.IsEqualApprox(cfg.CloseDuration, 0.65f), "CloseDuration must default to 0.65s.");
        Require(Mathf.IsEqualApprox(cfg.Turbulence, 1.70f), "Turbulence must default to 1.70.");
        Require(Mathf.IsEqualApprox(cfg.FlowSpeed, 0.60f), "FlowSpeed must default to 0.60.");
        Require(Mathf.IsEqualApprox(cfg.BleedRadius, 76.0f), "BleedRadius must default to 76.0.");
        Require(Mathf.IsEqualApprox(cfg.Splatter, 0.85f), "Splatter must default to 0.85.");
        Require(Mathf.IsEqualApprox(cfg.MaxDpr, 1.50f), "MaxDpr must default to 1.50.");

        float reach = InkModalConfig.MaxReachPixels(76f, 1.70f, 1.0f);
        float expectedReach = 76f * (0.95f * 1.70f + 0.35f) + (32f * 1.70f + 48f);
        Require(Mathf.IsEqualApprox(reach, expectedReach), $"MaxReach mismatch: {reach} vs {expectedReach}.");

        for (int i = 0; i <= 100; i++)
        {
            float t = i / 100f;
            float open = InkModalController.EaseOutQuart(t);
            float close = InkModalController.EaseInQuart(t);
            Require(Mathf.Abs(open - (1f - MathF.Pow(1f - t, 4f))) < 1e-5f, "EaseOutQuart formula drifted.");
            Require(Mathf.Abs(close - MathF.Pow(t, 4f)) < 1e-5f, "EaseInQuart formula drifted.");
        }
        // At t = 0.14, easeOutQuart reaches ~0.453 -> staggered reveal triggers promptly.
        Require(InkModalController.EaseOutQuart(0.14f) >= 0.45f, "easeOutQuart at t=0.14 must reach >= 0.45.");
    }

    private void VerifyLifecycleAndBurst()
    {
        _modal.ResetImmediate();
        Require(_modal.Phase == InkModalPhase.Dormant && !_modal.Visible && _modal.Renderer.IsDormant,
            "Reset modal must be dormant and hidden.");

        _showcase.OpenModal();
        _modal.SetProcess(false);
        _modal.StepManual(0.10f);
        Require(!_modal.IsContentRevealed && _showcase.RelayButton.Disabled,
            "Choices must stay locked before t=0.14 / progress=0.45.");

        _modal.StepManual(0.10f);
        Require(_modal.IsContentRevealed && !_showcase.RelayButton.Disabled && _showcase.RelayButton.HasFocus(),
            "Staggered reveal must unlock and focus choices once progress >= 0.45.");

        // Verify hot theme and quality switching.
        foreach (var preset in Enum.GetValues<InkThemePreset>())
        {
            _modal.SetTheme(preset);
            Require(_modal.ThemePreset == preset, $"SetTheme failed for {preset}.");
        }
        foreach (var tier in Enum.GetValues<InkQualityTier>())
        {
            _modal.SetQuality(tier);
            Require(_modal.Quality == tier, $"SetQuality failed for {tier}.");
        }
        _modal.SetTheme(InkThemePreset.Abyssal);
        _modal.SetQuality(InkQualityTier.Balanced);

        // Verify decision burst shockwave lifecycle (0.55s).
        _modal.TriggerBurst();
        _modal.SetProcess(false);
        Require(_modal.BurstProgress > 0f, "TriggerBurst did not start shockwave.");
        _modal.StepManual(0.25f);
        Require(_modal.BurstProgress > 0.35f && _modal.BurstProgress < 0.70f, "Burst progress did not advance smoothly.");
        _modal.StepManual(0.35f);
        Require(_modal.BurstProgress == 0f, "Burst did not finish after 0.55s.");

        // Verify mid-flight reversals stay continuous.
        _modal.StepManual(1.20f);
        Require(_modal.Phase == InkModalPhase.Open && Mathf.IsEqualApprox(_modal.Progress, 1f),
            "Modal did not complete opening by 1.35s.");
        _modal.CloseModal();
        _modal.SetProcess(false);
        _modal.StepManual(0.30f);
        float midClose = _modal.Progress;
        Require(midClose > 0.1f && midClose < 0.99f, "Mid-close progress was out of range.");
        _modal.OpenModal(_showcase.PanelControl);
        _modal.SetProcess(false);
        Require(Mathf.Abs(_modal.Progress - midClose) < 0.05f, "Reversing close->open caused a progress discontinuity.");

        bool closedFired = false;
        _modal.CloseModal(() => closedFired = true);
        _modal.SetProcess(false);
        _modal.StepManual(0.70f);
        Require(closedFired && _modal.Phase == InkModalPhase.Dormant && !_modal.Visible && !_modal.IsProcessing(),
            "Closed modal must fire callback, become dormant, and stop processing.");
    }

    private void VerifyAllocation()
    {
        for (int pass = 0; pass < 4; pass++) SampleProcessPass(false);
        SampleProcessPass(true);
    }

    private void SampleProcessPass(bool verify)
    {
        _showcase.OpenModal();
        _modal.SetProcess(false);
        for (int frame = 0; frame < 260; frame++)
        {
            if (frame == 120) _modal.TriggerBurst();
            if (frame == 165) _modal.CloseModal();
            _modal.SetProcess(false);
            long before = verify ? GC.GetAllocatedBytesForCurrentThread() : 0;
            _modal.StepManual(1f / 120f);
            long alloc = verify ? GC.GetAllocatedBytesForCurrentThread() - before : 0;
            if (verify && alloc != 0)
                throw new InvalidOperationException($"InkModalController allocated {alloc} bytes at frame {frame}.");
        }
        Require(_modal.Phase == InkModalPhase.Dormant && !_modal.Visible && !_modal.IsProcessing(),
            "Modal did not sleep after closing.");
    }

    private async Task VerifyProductionPrompt()
    {
        var prompt = new LiquidPrompt();
        Root.AddChild(prompt);
        try
        {
            await prompt.PrepareGlyphs();
            bool graphics = RenderingServer.GetRenderingDevice() != null;
            if (graphics) await WarmProductionDraw(prompt);
            var start = Stopwatch.GetTimestamp();
            prompt.Present(LiquidPromptKind.VoyageExit, new(UiText.Label("UI_SAVE_AND_EXIT"),
                UiText.Label("UI_VOYAGE_SAVE_FAILED"), new(UiText.Label("UI_RETRY_VOYAGE_SAVE"), prompt.Dismiss),
                new(UiText.Label("UI_CANCEL"), prompt.Dismiss),
                new(UiText.Label("UI_EXIT_WITHOUT_SAVING"), prompt.Dismiss)));
            double dispatch = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Require(prompt.ActiveTheme == InkThemePreset.Crimson, "Crisis prompt must select Crimson theme.");
            prompt.Controller.SetProcess(false);
            prompt.Controller.StepManual(0.08f);
            Require(!prompt.IsInteractive, "Production choices unlocked before reveal threshold.");
            prompt.Controller.StepManual(0.20f);
            Require(prompt.IsInteractive, "Production choices did not unlock at progress >= 0.45.");
            prompt.Controller.StepManual(1.15f);
            await ToSignal(this, SignalName.ProcessFrame);
            VerifyProductionLayout(prompt);
            if (!graphics) return;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GD.Print($"Production Crimson prompt dispatch {dispatch:F3} ms.");
            SaveFrame("11-production-crimson-open");
        }
        finally { prompt.Free(); }
    }

    private async Task VerifyDualNotificationChannels()
    {
        var hub = new UiPresentationHub { Name = "DualChannelCheck" };
        Root.AddChild(hub);
        try
        {
            const string latestTask = "登上灯室合上离合器，再启动港湾柴油发电机。";
            const string tipText = "靠近拉杆按 E 操作。";
            const string noteText = "值班簿 · 已记录主灯离合状态。";

            hub.SetPresenting(true);
            hub.ChangeInteractionStack(new(1, 0, false, SelectedLabel: "推动风门"));
            hub.Story.SetDialogueBusy(true);
            hub.Story.SetCaption("Station No. 7", "雾钟已切入主航道，请保持频段畅通。", 0.85f);
            hub.Story.QueueTaskHint("旧的已过时任务提示。");
            hub.Story.QueueTaskHint(latestTask);
            hub.Story.QueueTip(tipText);
            hub.Story.QueueTip(tipText);
            for (int i = 0; i < 16; i++) await ToSignal(this, SignalName.ProcessFrame);

            var caption = hub.Story.GetNode<Control>("Message");
            var side = hub.Story.GetNode<Control>("SideNotice");
            var sideBody = hub.Story.GetNode<Label>("SideNotice/Body");
            Vector2 view = Root.GetVisibleRect().Size;
            Rect2 captionRect = caption.GetGlobalRect();
            Require(hub.Story.GetNodeOrNull("CaptionInk") == null &&
                hub.Story.GetNodeOrNull("BackingFrame") == null &&
                hub.Story.GetNodeOrNull("Message/RadioSignal") == null,
                "Character speech captions must render as pure text without dynamic ink backing or signal bars.");
            Require(caption.IsVisibleInTree() && caption.Modulate == Colors.White,
                "Bottom radio caption must display during dialogue.");
            Require(!side.IsVisibleInTree() && !hub.Story.HasActiveSideNotice && hub.Story.QueuedSideNoticeCount == 2,
                $"Side notices must queue (deduped & replacing stale task) instead of popping during dialogue, got queued={hub.Story.QueuedSideNoticeCount}.");
            Require(captionRect.Position.Y > view.Y * 0.65f, $"Radio caption must dock at bottom, got {captionRect}.");

            hub.SetPresenting(false);
            Require(!hub.Story.Visible && !hub.Story.IsProcessing(),
                "Hiding presentation must immediately stop and hide pure-text captions.");
            hub.SetPresenting(true);
            Require(caption.IsVisibleInTree() && caption.Modulate == Colors.White && !side.IsVisibleInTree(),
                "Resuming presentation must restore pure-text captions without popping queued side notices.");

            // Caption cleared between queued calls while dialogue remains busy -> side notices must stay held.
            hub.Story.ClearCaption();
            Require(!caption.IsVisibleInTree(), "Clearing caption must hide the speech text immediately.");
            StepStory(hub.Story, 1.0f);
            Require(!side.IsVisibleInTree() && hub.Story.QueuedSideNoticeCount == 2,
                "Queued dialogue busy state must keep side notices suppressed during inter-line gaps.");

            // All dialogue ends -> brief post-dialogue buffer then first notice appears in upper-right dock.
            hub.Story.SetDialogueBusy(false);
            StepStory(hub.Story, NarrativeOverlay.PostDialogueDelaySeconds * 0.5f);
            Require(!side.IsVisibleInTree(), "Side notice must wait for the post-dialogue buffer.");
            StepStory(hub.Story, NarrativeOverlay.PostDialogueDelaySeconds);
            for (int i = 0; i < 20; i++) await ToSignal(this, SignalName.ProcessFrame);

            Rect2 sideRect = side.GetGlobalRect();
            Require(side.IsVisibleInTree() && sideBody.Text == latestTask && hub.Story.QueuedSideNoticeCount == 1,
                $"Expected latest task notice after dialogue ended, got visible={side.IsVisibleInTree()} text='{sideBody.Text}' queued={hub.Story.QueuedSideNoticeCount}.");
            Require(sideRect.Position.X > view.X * 0.55f && sideRect.Position.Y < view.Y * 0.35f,
                $"Task notice must dock at upper-right, got {sideRect}.");
            Require(!captionRect.Intersects(sideRect), "Bottom caption and side notice must never overlap.");
            if (RenderingServer.GetRenderingDevice() != null)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                SaveFrame("12-dual-notifications-hud");
            }

            // Doubled duration check (still visible past 5s) + new dialogue must NOT interrupt an already-read notice.
            StepStory(hub.Story, 5.0f);
            Require(side.IsVisibleInTree() && sideBody.Text == latestTask,
                "Task notice must remain visible past 5s with doubled duration (9.6s).");
            hub.Story.SetDialogueBusy(true);
            hub.Story.SetCaption("Station No. 7", "突发强风，注意甲板。", 0.75f);
            Require(side.IsVisibleInTree() && caption.IsVisibleInTree(),
                "New dialogue must not interrupt a side notice the player is already reading.");
            StepStory(hub.Story, 5.2f);
            Require(!side.IsVisibleInTree() && hub.Story.QueuedSideNoticeCount == 1,
                "After the active notice finishes during dialogue, queued notices must wait until dialogue ends.");

            // Dialogue finishes -> queued tip shows after buffer, followed by between-notice gap before log entry.
            hub.Story.QueueNote(noteText);
            hub.Story.ClearCaption();
            hub.Story.SetDialogueBusy(false);
            StepStory(hub.Story, NarrativeOverlay.PostDialogueDelaySeconds + 0.05f);
            Require(side.IsVisibleInTree() && sideBody.Text == tipText && hub.Story.QueuedSideNoticeCount == 1,
                $"Queued tip should appear next, got '{sideBody.Text}'.");
            StepStory(hub.Story, NarrativeOverlay.TipHintSeconds + 0.05f);
            Require(!side.IsVisibleInTree() && hub.Story.QueuedSideNoticeCount == 1,
                "Finished tip must leave a clean gap before the next queued notice.");
            StepStory(hub.Story, NarrativeOverlay.BetweenNoticesDelaySeconds + 0.05f);
            Require(side.IsVisibleInTree() && sideBody.Text == noteText && hub.Story.QueuedSideNoticeCount == 0,
                $"Queued log entry should appear after the inter-notice gap, got '{sideBody.Text}'.");
            StepStory(hub.Story, NarrativeOverlay.LogEntrySeconds + 0.05f);
            Require(!side.IsVisibleInTree() && !hub.Story.IsProcessing(),
                "NarrativeOverlay must stop _Process once all queued notices finish.");

            // Same-frame notice emitted right before dialogue starts must defer cleanly without flashing.
            hub.Story.QueueNote("同帧延迟记录");
            hub.Story.SetDialogueBusy(true);
            Require(!side.IsVisibleInTree() && !hub.Story.HasActiveSideNotice && hub.Story.QueuedSideNoticeCount == 1,
                "A notice queued in the same frame before dialogue starts must defer back to the queue.");
            hub.Story.SetDialogueBusy(false);
            StepStory(hub.Story, NarrativeOverlay.PostDialogueDelaySeconds + 0.05f);
            Require(side.IsVisibleInTree() && sideBody.Text == "同帧延迟记录",
                "Deferred same-frame notice must display after dialogue completes.");
        }
        finally { hub.Free(); }
    }

    private static void StepStory(NarrativeOverlay story, float totalSeconds)
    {
        const float step = 0.05f;
        float remaining = totalSeconds;
        while (remaining > 0f)
        {
            float dt = Mathf.Min(step, remaining);
            story._Process(dt);
            remaining -= dt;
        }
    }

    private async Task WarmProductionDraw(LiquidPrompt prompt)
    {
        prompt.PreparePipelines();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        prompt.FinishPipelinePreparation();
    }

    private static void VerifyProductionLayout(LiquidPrompt prompt)
    {
        var confirm = prompt.ButtonFor(LiquidPromptSlot.Confirm);
        var cancel = prompt.ButtonFor(LiquidPromptSlot.Cancel);
        Require(prompt.IsInteractive && confirm.HasFocus() && !cancel.Disabled, "Settled production choices did not activate.");
        var panel = prompt.GetNode<Control>("Panel");
        var alt = prompt.ButtonFor(LiquidPromptSlot.Alternative);
        var content = panel.GetNode<Control>("Content");
        var layout = content.GetNode<Control>("Layout");
        var title = layout.GetNode<Control>("Title");
        var message = layout.GetNode<Control>("Message");
        var choices = layout.GetNode<Control>("Choices");
        Require(panel.GetGlobalRect().Encloses(confirm.GetGlobalRect()) && panel.GetGlobalRect().Encloses(cancel.GetGlobalRect()),
            $"Production choices must stay strictly inside the safe panel rect. panel={panel.GetGlobalRect()} content={content.GetGlobalRect()} layout={layout.GetGlobalRect()} title={title.GetGlobalRect()} msg={message.GetGlobalRect()} choices={choices.GetGlobalRect()} confirm={confirm.GetGlobalRect()}");
    }

    private async Task MeasureFrames()
    {
        Root.HdrOutputRequested = false;
        Engine.MaxFps = 0;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        await MeasureBlock(viewport, "A1", false);
        await MeasureBlock(viewport, "B1", true);
        await MeasureBlock(viewport, "B2", true);
        await MeasureBlock(viewport, "A2", false);
    }

    private async Task MeasureBlock(Rid viewport, string label, bool active)
    {
        const int frames = 150;
        var wall = new double[frames];
        var cpu = new double[frames];
        var gpu = new double[frames];
        if (active)
        {
            _showcase.OpenModal();
            _modal.SetProcess(false);
            _modal.StepManual(1.40f);
        }
        else
        {
            _modal.ResetImmediate();
            _showcase.PanelControl.Hide();
        }
        for (int i = -40; i < frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            if (active) _modal.StepManual(1f / 60f);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (i < 0) continue;
            wall[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            cpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
            gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        }
        GD.Print($"FrostInk modal {label} wall {Quantiles(wall)}, render CPU {Quantiles(cpu)}, GPU {Quantiles(gpu)} ms (p50/p95/p99/max).");
    }

    private static string Quantiles(double[] values)
    {
        Array.Sort(values);
        int last = values.Length - 1;
        return $"{values[last / 2]:F3}/{values[(int)Math.Ceiling(values.Length * 0.95) - 1]:F3}/" +
            $"{values[(int)Math.Ceiling(values.Length * 0.99) - 1]:F3}/{values[last]:F3}";
    }

    private async Task RecordVisuals()
    {
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12", "Visual check requires D3D12.");
        Root.HdrOutputRequested = false;
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        GD.Print($"FrostInk target {Root.Size}, HDR 2D {Root.UseHdr2D}, GPU {RenderingServer.GetVideoAdapterName()}.");

        _modal.ResetImmediate();
        _showcase.PanelControl.Hide();
        await Capture("00-dormant");
        int dormantDraws = Root.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame);

        _showcase.OpenModal();
        _modal.SetProcess(false);
        await AdvanceAndCapture(0.06f, "01-early-splash");
        await AdvanceAndCapture(0.18f, "02-content-reveal");
        await AdvanceAndCapture(1.20f, "03-open-abyssal");

        _modal.TriggerBurst();
        _modal.SetProcess(false);
        await AdvanceAndCapture(0.18f, "04-burst-shockwave");
        _modal.StepManual(0.45f);

        _modal.SetTheme(InkThemePreset.Frost);
        await AdvanceAndCapture(0.05f, "05-theme-frost");
        _modal.SetTheme(InkThemePreset.Crimson);
        await AdvanceAndCapture(0.05f, "06-theme-crimson");
        _modal.SetTheme(InkThemePreset.Charcoal);
        await AdvanceAndCapture(0.05f, "07-theme-charcoal");
        _modal.SetTheme(InkThemePreset.Abyssal);

        _modal.CloseModal();
        _modal.SetProcess(false);
        await AdvanceAndCapture(0.32f, "08-closing-retract");
        await AdvanceAndCapture(0.40f, "09-dormant-zero-draws");
        int afterCloseDraws = Root.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame);
        Require(afterCloseDraws <= dormantDraws, $"Dormant ink modal leaked Canvas draws: {afterCloseDraws} > {dormantDraws}.");

        _modal.SetAppearance(1f, reduceMotion: true, reduceFlashes: false);
        _showcase.OpenModal();
        _modal.SetProcess(false);
        await Capture("10-reduced-motion");
        _modal.SetAppearance(1f, reduceMotion: false, reduceFlashes: false);
        _modal.ResetImmediate();
    }

    private async Task AdvanceAndCapture(float seconds, string name)
    {
        _modal.StepManual(seconds);
        await Capture(name);
    }

    private async Task Capture(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        SaveFrame(name);
    }

    private void SaveFrame(string name)
    {
        using var image = Root.GetTexture().GetImage();
        string output = OS.GetEnvironment("WATCHER_LIQUID_EVIDENCE");
        if (string.IsNullOrEmpty(output)) output = DefaultEvidence;
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(output));
        GD.Print($"FrostInk {name}: {_modal.Phase}, p={_modal.Progress:F4}, burst={_modal.BurstProgress:F3}, reach={_modal.Renderer.CurrentMaxReach:F1}px.");
        Require(image.SavePng(output.PathJoin(name + ".png")) == Error.Ok, "Could not save FrostInk modal screenshot.");
    }

    private static void Require(bool valid, string failure)
    {
        if (!valid) throw new InvalidOperationException(failure);
    }
}
