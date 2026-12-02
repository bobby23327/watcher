using Godot;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

public partial class IslandHlodAudit
{
    private const int FarDrawBudget = 25;
    private const int MidDrawBudget = 80;
    private const int BlendDrawBudget = 105;
    private const int DiagnosticPairs = 6;
    private const int DiagnosticSettleFrames = 2;
    private const int StationaryReadyDraws = 3;
    private const string SampleColumns = "wall_mean_ms,wall_p50_ms,wall_p95_ms,wall_p99_ms,wall_max_ms," +
        "root_gpu_p50_ms,root_gpu_p95_ms,root_gpu_p99_ms,root_gpu_max_ms";
    private const string StateColumns = "elapsed_ms,physics_frame,process_frame,desired,displayed,near_ready,mid_ready,far_ready,transitioning,mid_coverage";
    private const string PairColumns = "pair,shown_draws,hidden_draws,delta_draws,shown_visible_draws,hidden_visible_draws," +
        "shown_shadow_draws,hidden_shadow_draws";

    private readonly record struct DrawPair(FrameSample Shown, FrameSample Hidden)
    {
        internal int Delta => Shown.Total.Draws - Hidden.Total.Draws;
        internal string Row(int index) =>
            $"{index},{Shown.Total.Draws},{Hidden.Total.Draws},{Delta},{Shown.Visible.Draws},{Hidden.Visible.Draws},{Shown.Shadow.Draws},{Hidden.Shadow.Draws}";
    }

    private async Task RunMatrix()
    {
        using var summary = File.CreateText(Output("summary.csv"));
        summary.WriteLine("coast,zoom,tier,pose_to_ready_ms,entry_to_ready_ms,draw_delta_max,draw_delta_budget," + SampleColumns);
        foreach (var view in Views)
            foreach (int zoom in new[] { NormalZoom, TelescopeZoom })
                await MeasureView(view, zoom, summary);
    }

    private async Task MeasureView(CoastView view, int zoom, StreamWriter summary)
    {
        string label = $"{view.Id}-{zoom}x";
        var pose = FixedPose(view, zoom);
        var placedAt = ElapsedMs;
        Place(pose);
        await WaitForSettled(view.Id, label + "-cold.csv", timeoutSeconds: ColdGraphicsTimeoutSeconds);
        double readyMs = ElapsedMs;
        await WaitDraws(_options.Warmup);
        RequireFixedView(pose, view);
        var state = _presentation.Read(view.Id);
        var samples = await SampleFramesAtView(label, _options.Samples);
        CheckStable(view, state);
        SaveImage(label);
        var pairs = await MeasurePairs(view.Id);
        CheckStable(view, state);
        RequireFixedView(pose, view);
        int budget = DrawBudget(state);
        int peak = WritePairs(label, pairs, budget);
        WriteViewMetadata(label, view, pose);
        summary.WriteLine(FormattableString.Invariant($"{view.Id},{zoom},{state.Displayed},{readyMs - placedAt:F3},{readyMs:F3},{peak},{budget},") +
            DescribeSamples(samples));
        summary.Flush();
        GD.Print($"HLOD {label}: {state.Displayed}, ready {readyMs:F1} ms, peak paired draw delta {peak}, budget {budget}.");
    }

    private void CheckStable(CoastView view, Presentation previous)
    {
        var state = _presentation.Read(view.Id);
        if (!previous.IsSettled || !state.IsSettled || previous.Displayed != state.Displayed)
            throw new InvalidOperationException($"{view.Id} changed presentation during the stationary sample: {previous} -> {state}.");
        if (!_options.Baseline && state.Displayed is not (Tier.Far or Tier.Mid))
            throw new InvalidOperationException($"The offshore reference unexpectedly displayed {state.Displayed} for {view.Id}.");
    }

    private async Task<FrameSample[]> SampleFramesAtView(string label, int count)
    {
        var samples = new FrameSample[count];
        for (int i = 0; i < samples.Length; i++)
        {
            await DrawFrame();
            samples[i] = _frames.Read();
        }
        if (samples.Any(static frame => frame.Total.Draws <= 0 || frame.Total.Primitives <= 0 || frame.WallMs <= 0d))
            throw new InvalidOperationException($"Missing graphical frame counters at {label}.");
        if (!samples.Any(static frame => frame.RootGpuMs > 0d))
            throw new InvalidOperationException($"Missing root viewport GPU timestamps at {label}.");
        File.WriteAllLines(Output(label + "-frames.csv"), samples.Select(static frame => frame.Row()).Prepend(FrameSample.Columns));
        return samples;
    }

    private async Task<Presentation> WaitForSettled(string coastId, string traceFile, Tier? target = null,
        double timeoutSeconds = CoastTimeoutSeconds)
    {
        var started = Stopwatch.GetTimestamp();
        ulong physics = Engine.GetPhysicsFrames();
        int settledDraws = 0;
        var trace = new StringBuilder(StateColumns + "," + FrameSample.Columns + System.Environment.NewLine);
        Presentation status;
        try
        {
            do
            {
                await DrawFrame();
                status = _presentation.Read(coastId);
                AppendState(trace, ElapsedMs, status);
                trace.Append(',').AppendLine(_frames.Read().Row());
                settledDraws = IsStableAfterPlacement(status, target, physics) ? settledDraws + 1 : 0;
                if (settledDraws < StationaryReadyDraws && Stopwatch.GetElapsedTime(started).TotalSeconds > timeoutSeconds)
                    throw new TimeoutException($"{coastId} did not settle at {target?.ToString() ?? "the desired tier"}: {status}.");
            } while (settledDraws < StationaryReadyDraws);
        }
        finally
        {
            File.WriteAllText(Output(traceFile), trace.ToString());
        }
        return status;
    }

    private bool IsStableAfterPlacement(Presentation status, Tier? target, ulong physics)
    {
        if (Engine.GetPhysicsFrames() <= physics || !status.IsSettled || (target.HasValue && status.Displayed != target.Value))
            return false;
        var point = Voyage.GlobalPlayerPosition;
        return _presentation.RequiredReady(new((float)point.X, (float)point.Z));
    }

    private async Task WaitDraws(int count)
    {
        for (int frame = 0; frame < count; frame++) await DrawFrame();
    }

    private async Task<DrawPair[]> MeasurePairs(string coastId)
    {
        var scope = _presentation.VisibilityProbe(coastId);
        var pairs = new DrawPair[DiagnosticPairs];
        for (int i = 0; i < pairs.Length; i++)
        {
            await WaitDraws(DiagnosticSettleFrames);
            var visible = _frames.Read();
            using (scope())
            {
                await WaitDraws(DiagnosticSettleFrames);
                pairs[i] = new(visible, _frames.Read());
            }
        }
        await WaitDraws(DiagnosticSettleFrames);
        return pairs;
    }

    private int WritePairs(string label, DrawPair[] pairs, int budget)
    {
        File.WriteAllLines(Output(label + "-pairs.csv"), pairs.Select(static (pair, i) => pair.Row(i)).Prepend(PairColumns));
        int peak = pairs.Max(static pair => pair.Delta);
        if (peak <= 0)
            throw new InvalidOperationException($"No positive paired draw delta at {label}; the selected coast was not measured.");
        if (budget > 0 && peak > budget)
        {
            _withinBudget = false;
            GD.PushWarning($"{label} exceeded its island draw budget: {peak} > {budget}.");
        }
        return peak;
    }

    private int DrawBudget(Presentation state) => _options.Baseline ? 0 : state.Displayed switch
    {
        Tier.Far => FarDrawBudget,
        Tier.Mid => MidDrawBudget,
        _ => throw new InvalidOperationException($"No stationary offshore budget for {state.Displayed}.")
    };

    private void SaveImage(string label)
    {
        using var capture = new SdrReferenceCapture();
        string path = Output(label + ".png");
        if (capture.WritePng(Root, path) != Error.Ok) throw new IOException($"Cannot write {path}.");
    }

    private void WriteViewMetadata(string label, CoastView view, Pose pose)
    {
        var poseText = FormattableString.Invariant(
            $"coast={view.Id}; chart_eye={pose.Eye}; rotation_radians={pose.Rotation}; fov={Lens.Fov:F5}; keep_aspect={Lens.KeepAspect}; chart_origin={Voyage.Origin}");
        var conditions = FormattableString.Invariant(
            $"weather={_game.Station.Ocean.Preset}; weather_seed={_game.Station.Ocean.WeatherSeed}; clock_hour={Clock.Hour:F5}; wave_seconds={Clock.PlaybackSeconds:F5}; clock_rate={Clock.RateMultiplier:F2}");
        File.WriteAllLines(Output(label + "-view.txt"), [poseText, conditions]);
    }
}
