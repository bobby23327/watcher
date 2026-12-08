using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReleaseStartupControlTiming : Node
{
    private const ulong ObservationMicroseconds = 15_000_000;
    private const ulong FrameHitchMicroseconds = 33_333;
    private const double AudioReleaseSeconds = 0.6;
    private const string LaunchTimestampVariable = "WATCHER_AUDIT_LAUNCH_QPC";
    private const string FrameCsvVariable = "WATCHER_STARTUP_FRAME_CSV";
    private enum Landing { Harbour, Summit, Offshore }
    private readonly string _isolatedPath = $"user://startup-control-{Guid.NewGuid():N}";
    private long _launchTimestamp;
    private double _engineOffsetMs;
    private Landing _landing;
    private long _peakVideoBytes;
    private readonly record struct InputTiming(ulong Walk, ulong Board, ulong Standing, ulong Helm);

    public override void _Ready()
    {
        try
        {
            if (RenderingServer.GetRenderingDevice() == null)
                throw new InvalidOperationException("Release startup timing requires Forward+ and completed frames.");
            ConfigureRun();
            GetTree().NodeAdded += IsolatePatrol;
            GetTree().SceneChanged += OnSceneChanged;
        }
        catch (InvalidOperationException error) { Fail(error); }
    }

    private void ConfigureRun()
    {
        _landing = RequestedLanding(OS.GetCmdlineUserArgs());
        var timestamp = System.Environment.GetEnvironmentVariable(LaunchTimestampVariable);
        if (timestamp != null && (!long.TryParse(timestamp, CultureInfo.InvariantCulture, out _launchTimestamp) ||
            _launchTimestamp <= 0 || _launchTimestamp > Stopwatch.GetTimestamp()))
            throw new InvalidOperationException("The audit launcher must provide a valid Windows QPC timestamp.");
        if (_landing != Landing.Harbour && _launchTimestamp == 0)
            throw new InvalidOperationException("Saved landings require the isolated Release audit launcher.");
        if (_launchTimestamp != 0)
            _engineOffsetMs = Stopwatch.GetElapsedTime(_launchTimestamp).TotalMilliseconds - Time.GetTicksMsec();
        GetTree().Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
    }

    private void IsolatePatrol(Node node)
    {
        if (node is not Main patrol) return;
        patrol.SuspendOnFocusLoss = false;
        if (_launchTimestamp != 0) return;
        patrol.VoyageSavePath = _isolatedPath + ".json";
        patrol.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = _isolatedPath + ".cfg";
    }

    private async void OnSceneChanged()
    {
        var tree = GetTree();
        if (tree.CurrentScene is not Main patrol) return;
        tree.NodeAdded -= IsolatePatrol;
        tree.SceneChanged -= OnSceneChanged;
        try
        {
            await Measure(patrol);
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--camera-presentation") >= 0) await MeasureCameraPresentation(patrol);
            await SettleAudio(patrol, tree);
            tree.Quit();
        }
        catch (Exception failure) { Fail(failure); }
    }

    private async Task Measure(Main patrol)
    {
        ulong sceneReady = Time.GetTicksMsec();
        var viewport = GetTree().Root;
        if (!patrol.StreamStationRegions || patrol.Voyage == null || viewport.GetCamera3D() != patrol.Player.Lens)
            throw new InvalidOperationException("Release startup timing requires the official patrol and its player camera.");
        LogQuality(viewport);
        if (OS.GetCmdlineUserArgs().Contains("--check-release-oil-paint")) VerifyOilPaint(patrol);
        GD.Print($"Startup phase=scene_ready engine_ms={sceneReady} pending_placement={patrol.Voyage.IsPlacing}");
        ulong firstDraw = await FirstPlayerDraw(patrol);
        var frames = ObserveFirstFrames(firstDraw);
        var input = new StartupInputProbe(GetTree(), patrol);
        await input.WaitForControl();
        ulong control = Time.GetTicksMsec();
        VerifyLanding(patrol);
        var timing = await MeasureInput(input);
        var samples = await frames;
        WriteFrameSamples(samples);
        Report(sceneReady, firstDraw, control, timing, samples);
        ReportRenderHandoff(timing);
    }

    private static void VerifyOilPaint(Main patrol)
    {
        string path = Godot.FileAccess.FileExists(patrol.PaintProfilePath)
            ? patrol.PaintProfilePath : IslandVisit.ReleasePaintProfilePath;
        using var expected = new OilPaintProfile();
        var status = expected.LoadFrom(path);
        if (!OS.HasFeature("release") || status != Error.Ok)
            throw new InvalidOperationException($"Expected a Release oil paint profile at '{path}': {status}.");
        var actual = patrol.PaintProfile;
        if (actual.CurrentAlgorithm != expected.CurrentAlgorithm || actual.UsesDepthBrush != expected.UsesDepthBrush ||
            OilPaintProfile.Dials.Keys.Any(key => actual.Amount(key) != expected.Amount(key)))
            throw new InvalidOperationException($"The patrol did not apply the oil paint profile from '{path}'.");
        GD.Print($"Startup release oil paint verified source={path} algorithm={actual.CurrentAlgorithm} radius={actual.Amount("radius")}");
    }

    private async Task<ulong> FirstPlayerDraw(Main patrol)
    {
        do { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw); }
        while (patrol.GetViewport().Disable3D || patrol.GetViewport().GetCamera3D() != patrol.Player.Lens);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Time.GetTicksUsec();
    }

    private static Landing RequestedLanding(string[] arguments)
    {
        const string prefix = "--landing=";
        foreach (var argument in arguments)
            if (argument.StartsWith(prefix, StringComparison.Ordinal))
                return argument[prefix.Length..] switch
                {
                    "harbour" => Landing.Harbour,
                    "summit" => Landing.Summit,
                    "offshore" => Landing.Offshore,
                    var value => throw new InvalidOperationException($"Unknown startup audit landing {value}.")
                };
        return Landing.Harbour;
    }

    private void VerifyLanding(Main patrol)
    {
        bool summit = patrol.Station.IsLighthouseApproach(patrol.Player.GlobalPosition);
        bool offshore = patrol.Player.Piloting && patrol.Voyage.OpenedAtSea;
        var actual = offshore ? Landing.Offshore : summit ? Landing.Summit : Landing.Harbour;
        if (actual != _landing || patrol.Voyage.IsPlacing)
            throw new InvalidOperationException($"Expected {_landing}, got {actual} at {patrol.Player.GlobalPosition}.");
    }

    private async Task<InputTiming> MeasureInput(StartupInputProbe input)
    {
        if (_landing == Landing.Offshore) return new(0, 0, 0, await input.Drive());
        ulong walk = await input.Walk();
        if (_landing == Landing.Summit) return new(walk, 0, 0, 0);
        ulong board = await input.Board();
        await input.ConfirmBoarded();
        return new(walk, board, Time.GetTicksMsec(), 0);
    }

    private static void LogQuality(Window viewport)
    {
        var device = RenderingServer.GetRenderingDevice();
        var target = viewport.GetTexture().GetSize();
        if (target != (Vector2)viewport.Size || viewport.Scaling3DScale != 1f || viewport.Msaa3D != Viewport.Msaa.Msaa2X)
            throw new InvalidOperationException($"Expected native {viewport.Size}, scale 1, 2x MSAA. Got {target}, {viewport.Scaling3DScale}, {viewport.Msaa3D}.");
        GD.Print(FormattableString.Invariant($"Startup release viewport={viewport.Size} scale={viewport.Scaling3DScale} msaa={viewport.Msaa3D} gpu={device.GetDeviceName()} physics_hz={Engine.PhysicsTicksPerSecond}"));
    }

    private async Task<List<ulong>> ObserveFirstFrames(ulong firstDraw)
    {
        ulong previous = firstDraw;
        var intervals = new List<ulong>();
        // Include a stalled draw that begins in the observation window and finishes after it.
        while (previous - firstDraw < ObservationMicroseconds)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ulong now = Time.GetTicksUsec();
            intervals.Add(now - previous);
            previous = now;
            _peakVideoBytes = Math.Max(_peakVideoBytes, (long)Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed));
        }
        return intervals;
    }

    private static void WriteFrameSamples(List<ulong> samples)
    {
        var path = System.Environment.GetEnvironmentVariable(FrameCsvVariable);
        if (path == null) return;
        using var csv = File.CreateText(path);
        csv.WriteLine("start_usec,interval_usec");
        ulong start = 0;
        foreach (ulong interval in samples)
        {
            csv.WriteLine(FormattableString.Invariant($"{start},{interval}"));
            start += interval;
        }
    }

    private void Report(ulong sceneReady, ulong firstDraw, ulong control, InputTiming input, List<ulong> samples)
    {
        using var process = Process.GetCurrentProcess();
        samples.Sort();
        var overBudget = samples.FindAll(frame => frame > FrameHitchMicroseconds).Count;
        string timeBase = _launchTimestamp == 0 ? "engine" : "launch";
        GD.Print(FormattableString.Invariant($"Startup release landing={_landing} time_base={timeBase} scene_ready_ms={AtLaunch(sceneReady):F3} first_draw_ms={AtLaunch(firstDraw / 1000d):F3} control_ms={AtLaunch(control):F3} walk_input_ms={AtLaunch(input.Walk):F3} board_input_ms={AtLaunch(input.Board):F3} board_standing_ms={AtLaunch(input.Standing):F3} helm_input_ms={AtLaunch(input.Helm):F3} first_15s_longest_ms={samples[^1] / 1000d:F3} p95_ms={PercentileMs(samples, .95):F3} p99_ms={PercentileMs(samples, .99):F3} observed_frames={samples.Count} frames_over_33_ms={overBudget} working_peak_bytes={process.PeakWorkingSet64} render_peak_bytes={_peakVideoBytes}"));
    }

    private double AtLaunch(double engineMs) => engineMs == 0 ? 0 : engineMs + _engineOffsetMs;

    private void ReportRenderHandoff(InputTiming input)
    {
        if (!OS.HasFeature("release") || !OS.HasFeature("watcher_native_startup") ||
            DisplayServer.GetName() != "Windows" || RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return;
        long timestamp = StartupNativeStatus.RequiredReadyTimestamp;
        if (timestamp < 0) throw new InvalidOperationException("The native startup audit was not enabled.");
        double ready = RequiredReadyMs(timestamp);
        double playable = AtLaunch(_landing == Landing.Offshore ? input.Helm : input.Walk);
        if (ready >= playable + 1)
            throw new InvalidOperationException("The last required render call finished after the first playable input.");
        double tail = timestamp > 0 ? Math.Max(0, playable - ready) : -1;
        GD.Print(FormattableString.Invariant($"Startup render handoff required_ready_ms={ready:F3} post_compile_playable_ms={tail:F3}"));
    }

    private double RequiredReadyMs(long timestamp)
    {
        if (timestamp == 0) return 0;
        if (_launchTimestamp != 0) return Stopwatch.GetElapsedTime(_launchTimestamp, timestamp).TotalMilliseconds;
        return Time.GetTicksUsec() / 1000d - Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
    }

    private static double PercentileMs(List<ulong> ordered, double percentile) =>
        ordered[(int)Math.Ceiling(ordered.Count * percentile) - 1] / 1000d;

    private async Task SettleAudio(Main patrol, SceneTree tree)
    {
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        foreach (var voice in patrol.FindChildren("*", "AudioStreamPlayer", true, false))
            ((AudioStreamPlayer)voice).Stop();
        foreach (var voice in patrol.FindChildren("*", "AudioStreamPlayer3D", true, false))
            ((AudioStreamPlayer3D)voice).Stop();
        await ToSignal(tree.CreateTimer(AudioReleaseSeconds, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
    }

    private void Fail(Exception error)
    {
        GD.PushError(error.ToString());
        GetTree().Quit(1);
    }
}
