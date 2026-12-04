using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class LiquidModalTest : AsyncSceneTest
{
    private const string Showcase = "res://game/ui/liquid_modal/LiquidModalShowcase.tscn";
    private const string DefaultEvidence = "res://.godot/liquid-modal-qa";
    private LiquidModalShowcase _showcase;
    private LiquidModalController _modal;

    protected override async Task RunTest()
    {
        VerifyCurves();
        VerifyReversals();
        using var scene = GD.Load<PackedScene>(Showcase);
        _showcase = scene.Instantiate<LiquidModalShowcase>();
        Root.AddChild(_showcase);
        _showcase.GetNode<Timer>("Telemetry").Stop();
        _modal = _showcase.GetNode<LiquidModalController>("Modal");
        _modal.SetProcess(false);
        VerifyInteraction();
        VerifyAllocation();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--benchmark") >= 0) await MeasureFrames();
            else await RecordVisuals();
        }
        _showcase.Free();
        await VerifyProductionPrompt();
        GD.Print("PASS LiquidModalTest: inversion, ten reversals, focus gate, wet tail, dormant and managed allocations");
        Quit();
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
            prompt.Present(LiquidPromptKind.ReturnToBerth, new(UiText.Label("UI_RECOVERY"),
                UiText.Label("UI_RECOVERY_EXPLAIN"), new(UiText.Label("UI_CONFIRM_RETURN"), prompt.Dismiss),
                new(UiText.Label("UI_CANCEL"), prompt.Dismiss)));
            double dispatch = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var wavefront = prompt.GetNode<LiquidModalController>("Wavefront");
            wavefront.SetProcess(false);
            wavefront._Process(LiquidRevealState.InteractionSeconds);
            Require(!prompt.IsInteractive, "Production choices accepted input before their text was fully revealed.");
            wavefront._Process(LiquidRevealState.OpeningSeconds);
            await ToSignal(this, SignalName.ProcessFrame);
            VerifyProductionLayout(prompt, wavefront.Panel);
            if (!graphics) return;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GD.Print($"Liquid prompt prepared text dispatch {dispatch:F3} ms.");
            SaveFrame("11-production-open");
        }
        finally { prompt.Free(); }
    }

    private async Task WarmProductionDraw(LiquidPrompt prompt)
    {
        prompt.PreparePipelines();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        prompt.FinishPipelinePreparation();
    }

    private static void VerifyProductionLayout(LiquidPrompt prompt, Control panel)
    {
        var confirm = prompt.ButtonFor(LiquidPromptSlot.Confirm);
        var cancel = prompt.ButtonFor(LiquidPromptSlot.Cancel);
        Require(prompt.IsInteractive && confirm.HasFocus() && !cancel.Disabled, "Settled production choices did not activate.");
        var bounds = panel.GetGlobalRect();
        const float actionBand = 0.68f;
        float actionTop = bounds.Position.Y + bounds.Size.Y * actionBand;
        Require(bounds.Encloses(confirm.GetGlobalRect()) && bounds.Encloses(cancel.GetGlobalRect()) &&
            confirm.GetGlobalRect().GetCenter().Y >= actionTop && cancel.GetGlobalRect().GetCenter().Y >= actionTop,
            "Production choices must appear in the action area beneath the message.");
    }

    private static void VerifyCurves()
    {
        for (int sample = 0; sample <= 1000; sample++)
        {
            float p = sample / 1000f;
            float open = LiquidRevealState.InvertOpenCurve(p);
            float close = LiquidRevealState.InvertCloseCurve(p);
            Require(Mathf.Abs(1f - Mathf.Pow(1f - open, 3.8f) * Mathf.Exp(-2.4f * open) - p) < 0.000001f, "Open inverse drifted.");
            Require(Mathf.Abs(1f - Mathf.Pow(close, 2.9f) * (0.35f + 0.65f * close) - p) < 0.000001f, "Close inverse drifted.");
        }
        var state = new LiquidRevealState();
        state.Open();
        state.Advance(0.090f);
        Require(state.Progress > 0.65f && !state.IsInteractive, "Impact missed the early radius or unlocked early.");
        state.Advance(0.0101f);
        Require(state.IsInteractive, "Opening failed to unlock at 100 ms.");
        state.Advance(0.300f);
        Require(state.Phase == LiquidRevealPhase.Open, "Opening missed its 400 ms deadline.");
        state.Close();
        state.Advance(0.206f);
        Require(state.Progress == 0f && state.WetTrail > 0f, "Retraction did not leave a visible wet tail.");
        state.Advance(0.073f);
        Require(state.WetOpacity > 0f, "Wet tail dried early.");
        state.Advance(0.002f);
        Require(state.Phase == LiquidRevealPhase.Dormant && state.WetTrail == 0f, "Wet tail did not dry by 280 ms.");
    }

    private static void VerifyReversals()
    {
        var state = new LiquidRevealState();
        for (int timing = 1; timing <= 400; timing++)
        {
            state = default;
            state.Open();
            state.Advance(timing / 1000f);
            CheckReversal(ref state, false);
            state.Advance(0.064f);
            CheckReversal(ref state, true);
        }
    }

    private static void CheckReversal(ref LiquidRevealState state, bool opening)
    {
        var before = state;
        if (opening) state.Open();
        else state.Close();
        Require(state.Progress == before.Progress && state.Velocity == before.Velocity &&
            state.FlowAccum == before.FlowAccum && state.WetTrail == before.WetTrail,
            "A reversal changed an in-flight optical value.");
        state.Advance(0.000001f);
        Require(Mathf.Abs(state.Velocity - before.Velocity) < 0.12f,
            $"Radius velocity discontinuity: {before.Velocity} -> {state.Velocity}.");
    }

    private void VerifyInteraction()
    {
        _modal._Process(0.099);
        Require(_modal.Choices[0].Disabled, "A choice unlocked before the interaction gate.");
        _modal._Process(0.0011);
        Require(_modal.Choices[0].HasFocus() && !_modal.Choices[0].Disabled, "The first enabled choice did not receive focus.");
        for (int i = 0; i < 10; i++)
        {
            var prior = _modal.State;
            using var key = new InputEventKey { Keycode = i % 2 == 0 ? Key.Space : Key.Escape, Pressed = true };
            _showcase._Input(key);
            _modal.SetProcess(false);
            Require(prior.Progress == _modal.State.Progress && prior.Velocity == _modal.State.Velocity &&
                prior.FlowAccum == _modal.State.FlowAccum, "Real showcase key handler broke continuity.");
            Require(!_modal.Choices[0].HasFocus() && _modal.Choices[0].Disabled, "Choice did not yield focus immediately.");
            _modal._Process(0.008);
        }
        _modal.Close();
        _modal._Process(0.281);
        Require(!_modal.Visible && !_modal.IsProcessing(), "Dormant modal is still visible or processing.");
    }

    private void VerifyAllocation()
    {
        for (int pass = 0; pass < 6; pass++) SampleProcessPass(false);
        SampleProcessPass(true);
    }

    private void SampleProcessPass(bool verify)
    {
        _modal.Open();
        for (int frame = 0; frame < 140; frame++)
        {
            if (frame == 85) _modal.Close();
            _modal._Process(1.0 / 120.0);
            if (verify && _modal.LastProcessAllocatedBytes != 0)
                throw new InvalidOperationException($"Controller allocated {_modal.LastProcessAllocatedBytes} bytes at frame {frame}.");
        }
        Require(!_modal.Visible && !_modal.IsProcessing(), "Update did not stop on the last wet frame.");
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
        _modal.SignalIntegrity = 0.35f;
        _modal.WindSpeed = 4f;
        for (int i = -40; i < frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            if (active) DrivePeakLoad(i + 40);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (i < 0) continue;
            wall[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            cpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
            gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        }
        _modal.Close();
        _modal._Process(0.281);
        GD.Print($"Liquid modal {label} wall {Quantiles(wall)}, render CPU {Quantiles(cpu)}, GPU {Quantiles(gpu)} ms (p50/p95/p99/max).");
    }

    private void DrivePeakLoad(int frame)
    {
        int cycle = frame % 50;
        if (cycle is 0 or 23 or 38) _modal.Open();
        if (cycle is 13 or 30) _modal.Close();
        _modal.VoltageSag = 1f - cycle / 50f;
        _modal.SetProcess(false);
        _modal._Process(1.0 / 120.0);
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
        GD.Print($"Liquid modal target {Root.Size}, HDR 2D {Root.UseHdr2D}, GPU {RenderingServer.GetVideoAdapterName()}.");
        await Capture("00-dormant");
        _modal.TimeScale = 0.15f;
        await FirstInkFrame(viewport);
        await SampleTransitions();
        _modal.ReduceMotion = true;
        _modal.Open(new Vector2(0.09f, 0.26f));
        _modal.SetProcess(false);
        await AdvanceAndCapture(0.10, "10-reduced-offset");
        _modal.Close();
        _modal._Process(0.280 / _modal.TimeScale);
    }

    private async Task FirstInkFrame(Rid viewport)
    {
        var counter = RenderingServer.RenderingInfo.PipelineCompilationsCanvas;
        var before = RenderingServer.GetRenderingInfo(counter);
        long start = Stopwatch.GetTimestamp();
        _modal.Open();
        _modal.SetProcess(false);
        _modal._Process(0.040 / _modal.TimeScale);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print($"Liquid modal first ink: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3} ms, " +
            $"render CPU {RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport):F3} ms, " +
            $"canvas PSO count +{RenderingServer.GetRenderingInfo(counter) - before}.");
        SaveFrame("01-round");
    }

    private async Task SampleTransitions()
    {
        await AdvanceAndCapture(0.014, "02-splash");
        await AdvanceAndCapture(0.026, "03-fingers");
        await AdvanceAndCapture(0.030, "04-wavefront");
        await AdvanceAndCapture(0.290, "05-open");
        _modal.Close();
        await AdvanceAndCapture(0.070, "06-curl");
        await AdvanceAndCapture(0.095, "07-retract");
        await AdvanceAndCapture(0.061, "08-wet");
        await AdvanceAndCapture(0.055, "09-dormant");
    }

    private async Task AdvanceAndCapture(double simulatedSeconds, string name)
    {
        _modal._Process(simulatedSeconds / _modal.TimeScale);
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
        GD.Print($"Liquid modal {name}: {_modal.State.Phase}, p={_modal.State.Progress:F4}, v={_modal.State.Velocity:F4}.");
        Require(image.SavePng(output.PathJoin(name + ".png")) == Error.Ok, "Could not save liquid modal screenshot.");
    }

    private static void Require(bool valid, string failure)
    {
        if (!valid) throw new InvalidOperationException(failure);
    }
}
