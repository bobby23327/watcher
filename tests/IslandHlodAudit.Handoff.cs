using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

public partial class IslandHlodAudit
{
    private const float MidViewRadiusMeters = 780f;
    private const float FarSearchRadiusMeters = 3600f;
    private const float FarSearchStepMeters = 600f;
    private const int ReversalDraws = 4;
    private const int ApproachDraws = 120;
    private const int WeatherSettleDraws = 120;
    private const double WeatherAdaptationSeconds = 100d;

    private async Task RunWeather()
    {
        await WeatherViews("night", WeatherPreset.DeadCalm, NightHour);
        await WeatherViews("squall", WeatherPreset.Squall, DayHour);
    }

    private async Task WeatherViews(string label, WeatherPreset preset, double hour)
    {
        SetConditions(preset, hour);
        Place(FixedPose(Views[0], NormalZoom));
        await AdaptWeather(hour);
        foreach (var view in Views)
            foreach (int zoom in new[] { NormalZoom, TelescopeZoom })
            {
                var pose = FixedPose(view, zoom);
                string shot = $"{label}-{view.Id}-{zoom}x";
                Place(pose);
                await WaitForSettled(view.Id, shot + "-state.csv");
                await WaitDraws(WeatherSettleDraws);
                RequireFixedView(pose, view);
                SaveImage(shot);
                WriteViewMetadata(shot, view, pose);
            }
    }

    private async Task AdaptWeather(double hour)
    {
        double start = Clock.PlaybackSeconds;
        long started = Stopwatch.GetTimestamp();
        if (Clock.SetRateMultiplier(IslandClock.MaxRate) != Error.Ok)
            throw new InvalidOperationException("The weather preview refused accelerated settling.");
        while (Clock.PlaybackSeconds - start < WeatherAdaptationSeconds)
        {
            await DrawFrame();
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > CoastTimeoutSeconds)
                throw new TimeoutException("The weather preview did not settle.");
        }
        if (Clock.SetRateMultiplier(0d) != Error.Ok || Clock.SetHour(hour) != Error.Ok)
            throw new InvalidOperationException("The weather preview refused the fixed capture hour.");
    }

    private async Task RunHandoff()
    {
        if (_options.Baseline) throw new ArgumentException("The HLOD handoff suite requires the candidate runtime.");
        foreach (var view in Views) await ObserveHandoff(view);
    }

    private async Task ObserveHandoff(CoastView view)
    {
        string coast = view.Id;
        var far = await FindFarView(view);
        var middle = RadialPose(view, MidViewRadiusMeters, TelescopeZoom);
        var near = RadialPose(view, NearViewRadiusMeters, NormalZoom);
        Place(middle);
        await MeasureBlend(coast);
        RequireFixedView(middle, view);
        SaveImage(coast + "-mid");
        WritePairs(coast + "-mid", await MeasurePairs(coast), MidDrawBudget);
        await CaptureBlend(view, far, middle);
        await ReverseDuringBlend(coast, far, middle);
        await ApproachNear(view, near);
        RequireFixedView(near, view);
        SaveImage(coast + "-near");
    }

    private async Task<Pose> FindFarView(CoastView view)
    {
        float start = MidViewRadiusMeters + FarSearchStepMeters;
        for (float radius = start; radius <= FarSearchRadiusMeters; radius += FarSearchStepMeters)
        {
            var pose = RadialPose(view, radius, NormalZoom);
            Place(pose);
            string label = FormattableString.Invariant($"{view.Id}-far-{radius:F0}");
            var state = await WaitForSettled(view.Id, label + "-state.csv");
            if (state.Displayed != Tier.Far) continue;
            RequireFixedView(pose, view);
            WritePairs(label, await MeasurePairs(view.Id), FarDrawBudget);
            SaveImage(label);
            return pose;
        }
        throw new InvalidOperationException($"Could not find a settled Far view for {view.Id}.");
    }

    private async Task MeasureBlend(string coastId)
    {
        long started = Stopwatch.GetTimestamp();
        var trace = StartTransitionTrace();
        var pairs = new List<DrawPair>();
        var hide = _presentation.VisibilityProbe(coastId);
        do
        {
            await DrawFrame();
            var state = TraceDraw(trace, coastId, "promote");
            if (state.IsFarMidBlend)
            {
                var visible = _frames.Read();
                using (hide())
                {
                    await DrawFrame();
                    if (TraceDraw(trace, coastId, "promote-hidden").IsFarMidBlend)
                        pairs.Add(new(visible, _frames.Read()));
                }
            }
            if (state.IsSettled && state.Displayed == Tier.Mid) break;
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > CoastTimeoutSeconds)
                throw new TimeoutException($"{coastId} did not promote to Mid.");
        } while (true);
        File.WriteAllText(Output(coastId + "-blend-trace.csv"), trace.ToString());
        if (pairs.Count == 0) throw new InvalidOperationException($"No adjacent Far/Mid blend pair at {coastId}.");
        int peak = WritePairs(coastId + "-blend", pairs.ToArray(), BlendDrawBudget);
        GD.Print($"HLOD {coastId} blend: peak paired draw delta {peak}, budget {BlendDrawBudget}.");
    }

    private async Task CaptureBlend(CoastView view, Pose far, Pose middle)
    {
        string label = view.Id + "-blend";
        Place(far);
        await WaitForSettled(view.Id, label + "-far-return.csv", Tier.Far);
        Place(middle);
        long started = Stopwatch.GetTimestamp();
        do
        {
            await DrawFrame();
            var state = _presentation.Read(view.Id);
            if (state.IsFarMidBlend)
            {
                RequireFixedView(middle, view);
                SaveImage(label);
                WriteViewMetadata(label, view, middle);
                return;
            }
            if ((state.IsSettled && state.Displayed == Tier.Mid) ||
                Stopwatch.GetElapsedTime(started).TotalSeconds > CoastTimeoutSeconds)
                throw new InvalidOperationException($"Could not capture a displayed Far/Mid blend for {view.Id}.");
        } while (true);
    }

    private async Task ReverseDuringBlend(string coastId, Pose far, Pose middle)
    {
        var trace = StartTransitionTrace();
        var observed = new HashSet<Tier>();
        foreach (var (pose, target) in new[] { (far, Tier.Far), (middle, Tier.Mid), (far, Tier.Far), (middle, Tier.Mid) })
        {
            Place(pose);
            for (int i = 0; i < ReversalDraws; i++)
            {
                await DrawFrame();
                if (TraceDraw(trace, coastId, $"reverse-to-{target}").Desired == target)
                    observed.Add(target);
            }
        }
        File.WriteAllText(Output(coastId + "-reversal-trace.csv"), trace.ToString());
        if (!observed.SetEquals([Tier.Far, Tier.Mid]))
            throw new InvalidOperationException($"{coastId} did not register both rapid reversal targets.");
        await WaitForSettled(coastId, coastId + "-reversal-settle.csv", Tier.Mid);
    }

    private async Task ApproachNear(CoastView view, Pose near)
    {
        var trace = StartTransitionTrace();
        for (int i = 1; i <= ApproachDraws; i++)
        {
            float radius = Mathf.Lerp(MidViewRadiusMeters, NearViewRadiusMeters, i / (float)ApproachDraws);
            Place(RadialPose(view, radius, NormalZoom));
            await DrawFrame();
            TraceDraw(trace, view.Id, "approach");
        }
        File.WriteAllText(Output(view.Id + "-approach-trace.csv"), trace.ToString());
        await WaitForSettled(view.Id, view.Id + "-near-ready.csv", Tier.Near);
        var center = _presentation.Definition(view.Id).Center;
        if (!_presentation.RequiredReady(center))
            throw new InvalidOperationException($"{view.Id} reached Near before the coast was ready.");
    }

    private static StringBuilder StartTransitionTrace() => new("phase," + StateColumns + "," + FrameSample.Columns + System.Environment.NewLine);

    private Presentation TraceDraw(StringBuilder trace, string coastId, string phase)
    {
        var state = _presentation.Read(coastId);
        trace.Append(phase).Append(',');
        AppendState(trace, ElapsedMs, state);
        trace.Append(',').AppendLine(_frames.Read().Row());
        if (!state.IsReady) throw new InvalidOperationException($"{coastId} lost its ready presentation during {phase}: {state}.");
        return state;
    }
}
