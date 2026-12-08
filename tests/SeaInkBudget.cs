using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Watcher.Domain.Investigation;

[GlobalClass]
public partial class SeaInkBudget : AsyncSceneTest
{
    // Pure procedural double-layer domain warping (fbm3 + fbm5 + fbm3 + radial droplets) budgets at 1080p HDR2D 2x MSAA.
    // Approved procedural shader upgrade exception (still leaves >14ms headroom inside a 16.67ms 60Hz frame).
    private const double FocusCaptionBudgetMs = 0.45, DiscoveryBudgetMs = 0.55, MenuBudgetMs = 1.60;
    private const double LiquidPromptBudgetMs = 0.85;
    private const int PairCount = 4, FramesPerBlock = 72, WarmupFrames = 48, CaptureTimeoutFrames = 120;
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.50);
    private static readonly Vector2I RasterSize = new(1920, 1080);
    private static readonly Vector2 Wind = new(0.48f, -0.24f);
    private const float Gale = 0.55f, VoltageSag = 0.2f, RadioIntegrity = 0.64f;
    private const string Caption = "这里是第七海事岸台。例行通联核验，请将来讯呼号记入值班簿。"
        + "海上风势正在转强，请保持守听并等待下一次通联。";
    private const string Note = "已确认第七海事岸台呼号。";

    private enum Mode { Idle, FocusCaption, Discovery, Pause, Settings, SettingsPrompt, Logbook }
    private readonly record struct Scenario(string Name, Mode Mode, double BudgetMs, SettingsPanel.Page Page = default);
    private readonly record struct Quantiles(double P50, double P95, double P99)
    {
        public override string ToString() => FormattableString.Invariant($"{P50:F4}/{P95:F4}/{P99:F4}");
    }
    private sealed record Block(double[] Samples, int MinDraws, int MaxDraws, double WallSeconds);

    private SubViewport _view, _preview;
    private UiPresentationHub _presentation, _discovery;
    private PatrolMenu _pause;
    private SettingsPanel _settings;
    private WatchLogbook _logbook;
    private Surf _shore;
    private LighthouseBeacon _beacon;

    protected override async Task RunTest()
    {
        ConfigureRun();
        await Draw();
        BuildFixture();
        using var frozen = await CaptureBackdrop();
        bool passed = true;
        try
        {
            _settings.GetNode<TextureRect>("%PreviewImage").Texture = frozen.Sharp;
            ReportRun();
            foreach (var scenario in Scenarios()) passed &= await Compare(scenario, frozen);
        }
        finally
        {
            _view.Free();
            _shore.Free();
            _beacon.Free();
        }
        Require(passed, "FrostInk UI exceeded a GPU budget (see the per-scenario results).");
        GD.Print("PASS SeaInkBudget, idle Canvas draws and active procedural ink UI GPU budgets");
        Quit();
    }

    private void ConfigureRun()
    {
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12" &&
            RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && RenderingServer.GetRenderingDevice() != null,
            "SeaInkBudget requires D3D12 Forward+.");
        Require(!OS.GetCmdlineArgs().Contains("--fixed-fps"), "SeaInkBudget requires wall-clock frames.");
        Root.Disable3D = true;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Root.HdrOutputRequested = false;
        Root.Size = RasterSize;
        Engine.MaxFps = 0;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
    }

    private void BuildFixture()
    {
        _view = new SubViewport
        {
            Size = RasterSize, Size2DOverride = Root.ContentScaleSize, Size2DOverrideStretch = true,
            UseHdr2D = true, Disable3D = true, GuiDisableInput = true, Msaa3D = Root.Msaa3D,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        Root.AddChild(_view);
        _presentation = AddPresentation();
        _pause = BuildPause();
        _settings = BuildSettings();
        _logbook = BuildLogbook();
        _preview = _settings.GetNode<SubViewport>("%PreviewViewport");
        Require(_view.GetTexture().GetSize() == (Vector2)RasterSize, "The GPU target is not 1920x1080.");
        RenderingServer.ViewportSetMeasureRenderTime(_view.GetViewportRid(), true);
    }

    private WatchLogbook BuildLogbook()
    {
        var book = new WatchLogbook();
        _presentation.AddChild(book);
        var fact = new InvestigationFact(InvestigationJournal.StationSevenCallSignId, InvestigationJournal.WatchReceiverSource, 1394);
        var entry = Main.PresentFact(fact);
        book.Open([entry], _presentation.InkTheme);
        var row = book.FindChildren("*", "Button", owned: false).OfType<Button>()
            .Single(button => button.AccessibilityName == entry.Title);
        row.EmitSignal(Button.SignalName.Pressed);
        book.CloseBook(immediate: true);
        return book;
    }

    private UiPresentationHub AddPresentation()
    {
        var presentation = new UiPresentationHub();
        _view.AddChild(presentation);
        presentation.Apply(UiPreferences.Defaults);
        presentation.SetWind(Wind, Gale);
        presentation.SetVoltageSag(VoltageSag);
        return presentation;
    }

    private PatrolMenu BuildPause()
    {
        using var scene = LoadScene("res://game/main.tscn");
        var patrol = scene.Instantiate();
        var original = patrol.GetNode<PatrolMenu>("PatrolBreak");
        patrol.RemoveChild(original);
        patrol.Free();
        original.Visible = false;
        _view.AddChild(original);
        var menu = original.GetNode<Control>("Menu");
        _presentation.StyleMenu(menu);
        foreach (string name in new[] { "Logbook", "SaveAndExit", "RecoverVoyage", "RestartVoyage" })
            original.GetNode<Button>($"Menu/Card/Padding/Actions/{name}").Show();
        return original;
    }

    private SettingsPanel BuildSettings()
    {
        using var scene = LoadScene("res://game/settings/settings_panel.tscn");
        _shore = new Surf();
        _beacon = new LighthouseBeacon();
        var panel = scene.Instantiate<SettingsPanel>();
        panel.ConfigPath = $"user://sea-ink-budget-{Guid.NewGuid():N}.cfg";
        panel.Shore = _shore;
        panel.Beacon = _beacon;
        panel.UseSessionBackdrop();
        _view.AddChild(panel);
        panel.ApplySeaInkTheme(_presentation.InkTheme, SeaInkAssets.PreviewAperture);
        panel.GetNode<Label>("%PreviewTitle").Text = UiText.Label("UI_SETTINGS_PREVIEW_SITE");
        using var state = new ConfigFile();
        foreach (var page in Enum.GetValues<SettingsPanel.Page>())
        {
            var controls = (ISettingsPage)panel.GetPage<Control>(page);
            controls.Capture(state);
            controls.Edit(state);
        }
        return panel;
    }

    private async Task<PauseFrame> CaptureBackdrop()
    {
        var source = new ColorRect { Color = new Color("#5e7d88") };
        _view.AddChild(source);
        source.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var sky = new ColorRect { Color = new Color("#a8bbc0"), AnchorRight = 1f, AnchorBottom = 0.45f };
        source.AddChild(sky);
        using var capture = new PauseFrameCapture();
        var completion = new TaskCompletionSource<PauseFrameCapture.Result>();
        capture.Request(_view, frame => completion.SetResult(frame));
        for (int i = 0; i < CaptureTimeoutFrames && !completion.Task.IsCompleted; i++) await Draw();
        Require(completion.Task.IsCompleted, "The frozen HDR source did not publish in time.");
        source.Free();
        return (await completion.Task) switch
        {
            PauseFrameCapture.Result.Captured captured => captured.Frame,
            PauseFrameCapture.Result.Failed failed => throw new InvalidOperationException(failed.Detail),
            _ => throw new InvalidOperationException("The capture returned an unknown result."),
        };
    }

    private static IEnumerable<Scenario> Scenarios()
    {
        var prompt = new Scenario("settings-controls+liquid-prompt", Mode.SettingsPrompt,
            LiquidPromptBudgetMs, SettingsPanel.Page.Controls);
        if (OS.GetCmdlineUserArgs().Contains("--liquid-prompt-only"))
        {
            yield return prompt;
            yield break;
        }
        yield return new("focus+caption", Mode.FocusCaption, FocusCaptionBudgetMs);
        yield return new("discovery-rim+note", Mode.Discovery, DiscoveryBudgetMs);
        yield return new("pause", Mode.Pause, MenuBudgetMs);
        foreach (var page in Enum.GetValues<SettingsPanel.Page>())
            yield return new($"settings-{page}", Mode.Settings, MenuBudgetMs, page);
        yield return prompt;
        yield return new("logbook-detail", Mode.Logbook, MenuBudgetMs);
    }

    private async Task<bool> Compare(Scenario scenario, PauseFrame frozen)
    {
        var baseline = new Block[PairCount];
        var active = new Block[PairCount];
        var comparison = scenario.Mode == Mode.SettingsPrompt
            ? new Scenario("settings-controls", Mode.Settings, MenuBudgetMs, scenario.Page) : default;
        await Warmup(scenario, frozen);
        for (int pair = 0; pair < PairCount; pair++)
        {
            bool activeFirst = pair % 2 == 1;
            var first = await Measure(activeFirst ? scenario : comparison, frozen);
            var second = await Measure(activeFirst ? comparison : scenario, frozen);
            baseline[pair] = activeFirst ? second : first;
            active[pair] = activeFirst ? first : second;
        }
        return Report(scenario, baseline, active);
    }

    private async Task<Block> Measure(Scenario scenario, PauseFrame frozen)
    {
        await Warmup(scenario, frozen);
        return await Sample(scenario);
    }

    private async Task Warmup(Scenario scenario, PauseFrame frozen)
    {
        Present(scenario, frozen);
        long start = Stopwatch.GetTimestamp();
        TimeSpan settle = scenario.Mode == Mode.Idle ? TimeSpan.FromSeconds(0.15) : SettleTime;
        for (int i = 0; i < WarmupFrames || Stopwatch.GetElapsedTime(start) < settle; i++) await Draw();
        VerifyVisible(scenario);
    }

    private void Present(Scenario scenario, PauseFrame frozen)
    {
        ClearPresentation();
        switch (scenario.Mode)
        {
            case Mode.Idle: break;
            case Mode.FocusCaption: ShowCaption(); break;
            case Mode.Discovery:
                _discovery = AddPresentation();
                _discovery.SetPresenting(true);
                _discovery.Story.QueueNote(Note);
                break;
            case Mode.Pause:
                _presentation.ShowBackdrop(frozen);
                _pause.OpenMenu(UiPreferences.Defaults, InkQualityTier.Balanced, Wind, Gale);
                _pause.GetNode<Button>("Menu/Card/Padding/Actions/Resume").GrabFocus();
                break;
            case Mode.Settings: ShowSettings(scenario.Page, frozen); break;
            case Mode.SettingsPrompt: ShowSettingsPrompt(scenario.Page, frozen); break;
            case Mode.Logbook:
                _presentation.SetReading(true);
                _presentation.ShowBackdrop(frozen);
                var fact = new InvestigationFact(InvestigationJournal.StationSevenCallSignId, InvestigationJournal.WatchReceiverSource, 1394);
                var entry = Main.PresentFact(fact);
                _logbook.Open([entry], _presentation.InkTheme);
                var row = _logbook.FindChildren("*", "Button", owned: false).OfType<Button>()
                    .Single(button => button.AccessibilityName == entry.Title);
                row.EmitSignal(Button.SignalName.Pressed);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
    }

    private void ClearPresentation()
    {
        _discovery?.Free();
        _discovery = null;
        _presentation.SetPresenting(false);
        _presentation.Story.ResetImmediate();
        _presentation.ClearBackdrop();
        _presentation.SetReading(false);
        _presentation.Prompts.ResetImmediate();
        _pause.CloseMenu(immediate: true);
        _settings.ResetInkImmediate();
        _settings.Hide();
        _logbook.CloseBook(immediate: true);
    }

    private void ShowCaption()
    {
        _presentation.SetPresenting(true);
        _presentation.ChangeFocus(new(PatrolInteractionKind.PushDoor, 1, "patrol_interact", false));
        _presentation.Story.SetCaption("STATION 07", Caption, RadioIntegrity);
    }

    private void ShowSettings(SettingsPanel.Page page, PauseFrame frozen)
    {
        _presentation.ShowBackdrop(frozen);
        _settings.SelectPage(page);
        _settings.Show();
        _settings.PresentInkForMeasure();
        _settings.GetNode<HBoxContainer>("%Tabs").GetChild<Button>((int)page).GrabFocus();
    }

    private void ShowSettingsPrompt(SettingsPanel.Page page, PauseFrame frozen)
    {
        ShowSettings(page, frozen);
        _presentation.Prompts.Present(LiquidPromptKind.SettingsBack, new("保存设置？",
            "你有尚未保存的设置。", new("保存", _settings.Hide), new("继续编辑", _settings.Show),
            new("放弃", _settings.Hide), LiquidPromptSlot.Cancel));
    }

    private void VerifyVisible(Scenario scenario)
    {
        Require(_view.Disable3D && _preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "Only UI work belongs in the measured viewport.");
        switch (scenario.Mode)
        {
            case Mode.Idle:
                Require(!_presentation.IsProcessing() && !_presentation.FindChildren("*", "", true, false)
                    .Any(node => node.IsProcessing() || node.IsPhysicsProcessing()), "Idle UI has a processing callback.");
                break;
            case Mode.FocusCaption:
                var body = _presentation.Story.GetNode<Label>("Message/Text");
                Require(_presentation.GetNode<Control>("InteractionFocus").IsVisibleInTree() &&
                    body.IsVisibleInTree() && body.GetLineCount() > 1, "The focus and multiline caption must both be visible.");
                break;
            case Mode.Discovery:
                Require(_discovery.Story.IsVisibleInTree(),
                    "The discovery note expired during sampling.");
                break;
            case Mode.Pause:
                Require(_presentation.HasBackdrop && _pause.Visible, "The pause layer must show the frozen HDR backdrop.");
                break;
            case Mode.Settings:
            case Mode.SettingsPrompt: VerifySettings(scenario); break;
            case Mode.Logbook:
                Require(_presentation.HasBackdrop && _logbook.FindChild("Illustration", owned: false) is TextureRect
                     illustration && illustration.IsVisibleInTree(), "The event article and its illustration must be visible.");
                break;
        }
    }

    private void VerifySettings(Scenario scenario)
    {
        Require(_presentation.HasBackdrop && _settings.GetPage<Control>(scenario.Page).IsVisibleInTree(),
            "The settings page must show over the frozen HDR backdrop.");
        if (scenario.Mode != Mode.SettingsPrompt) return;
        Require(_presentation.Prompts.Phase == LiquidRevealPhase.Open &&
            _presentation.Prompts.ButtonFor(LiquidPromptSlot.Alternative).IsVisibleInTree(),
            "The three-choice FrostInk prompt must complete its reveal before sampling.");
    }

    private async Task<Block> Sample(Scenario scenario)
    {
        var rid = _view.GetViewportRid();
        var samples = new double[FramesPerBlock];
        int minDraws = int.MaxValue, maxDraws = 0;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples.Length; i++)
        {
            await Draw();
            samples[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
            Require(double.IsFinite(samples[i]) && samples[i] > 0, "The viewport GPU timer returned an invalid sample.");
            int draws = _view.GetRenderInfo(Viewport.RenderInfoType.Canvas, Viewport.RenderInfo.DrawCallsInFrame);
            minDraws = Math.Min(minDraws, draws);
            maxDraws = Math.Max(maxDraws, draws);
        }
        bool idle = scenario.Mode == Mode.Idle;
        Require(idle ? maxDraws == 0 : minDraws > 0,
            $"Unexpected Canvas draw count for {scenario.Name ?? "idle"}: {minDraws}–{maxDraws}.");
        VerifyVisible(scenario);
        return new(samples, minDraws, maxDraws, Stopwatch.GetElapsedTime(start).TotalSeconds);
    }

    private void ReportRun()
    {
        string engine = OS.IsDebugBuild() ? "Debug" : "Release";
        string managed = typeof(SeaInkBudget).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        GD.Print($"SeaInkBudget {RasterSize.X}x{RasterSize.Y} HDR2D, 2x MSAA (logical {_view.Size2DOverride}, window {Root.Size}), " +
            $"{RenderingServer.GetVideoAdapterName()} D3D12 {RenderingServer.GetVideoAdapterApiVersion()}, " +
            $"Godot {Engine.GetVersionInfo()["string"]}, engine {engine}, managed {managed}, template={OS.HasFeature("template")}.");
        string warmup = FormattableString.Invariant($"{WarmupFrames} frames and {SettleTime.TotalSeconds:F2}s minimum settle");
        GD.Print($"{PairCount} alternating A/B pairs, {FramesPerBlock} samples per block, {warmup}, " +
            $"vsync {DisplayServer.WindowGetVsyncMode(Root.GetWindowId())}. A is empty Canvas or the matching page without a prompt.");
    }

    private static bool Report(Scenario scenario, Block[] baseline, Block[] active)
    {
        var off = Describe(baseline.SelectMany(block => block.Samples));
        var on = Describe(active.SelectMany(block => block.Samples));
        double[] deltas = baseline.Zip(active, (a, b) => Describe(b.Samples).P95 - Describe(a.Samples).P95).ToArray();
        double delta = Describe(deltas).P50;
        bool passed = delta <= scenario.BudgetMs;
        string pairs = string.Join(", ", deltas.Select(value => FormattableString.Invariant($"{value:F4}")));
        string budget = FormattableString.Invariant($"paired P95 delta={delta:F4}, budget={scenario.BudgetMs:F2}");
        string wall = FormattableString.Invariant($"sample wall seconds A={baseline.Sum(b => b.WallSeconds):F2} B={active.Sum(b => b.WallSeconds):F2}");
        GD.Print($"{(passed ? "PASS" : "FAIL")} {scenario.Name} GPU ms (P50/P95/P99) A={off} B={on}, {budget}, pairs=[{pairs}], " +
            $"Canvas draws A={baseline.Min(b => b.MinDraws)}–{baseline.Max(b => b.MaxDraws)} " +
            $"B={active.Min(b => b.MinDraws)}–{active.Max(b => b.MaxDraws)}, " +
            $"{wall}.");
        return passed;
    }

    private static Quantiles Describe(IEnumerable<double> samples)
    {
        var sorted = samples.Order().ToArray();
        return new(Percentile(sorted, 0.5), Percentile(sorted, 0.95), Percentile(sorted, 0.99));
    }

    private static double Percentile(double[] sorted, double fraction)
    {
        double index = (sorted.Length - 1) * fraction;
        int floor = (int)index;
        return sorted[floor] + (sorted[(int)Math.Ceiling(index)] - sorted[floor]) * (index - floor);
    }

    private async Task Draw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static PackedScene LoadScene(string path) => GD.Load<PackedScene>(path)
        ?? throw new InvalidOperationException($"Missing UI scene {path}.");

    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }
}
