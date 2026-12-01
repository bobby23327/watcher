using Godot;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OceanHillReplay
{
    private sealed record Distribution(int n, double p50, double p95, double p99, double mean);
    private readonly record struct BakeStamp(ulong frame, ulong duration);
    private const int TimingFrames = 180;

    private async Task MeasureTiming(HillRoute route, bool enabled)
    {
        await SettleAt(route.Crest, route.Forward);
        LockTimingView(route);
        SetView(enabled ? OceanHillView.Full : OceanHillView.WavesOnly);
        Sea.SetHillStrengthPreview(enabled ? 1f : 0f);
        Sea.SetHillGpuTiming(true);
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        await Frames(90);
        var device = RenderingServer.GetRenderingDevice();
        var root = new ViewportGpuTimestamps(device, viewport);
        var bakes = new BakeCollector(device);
        var wall = new double[TimingFrames];
        GD.Print($"Starting {TimingFrames} wall-clock frames; macro field enabled: {enabled}.");
        Require(Clock.SetRateMultiplier(1f) == Error.Ok, "Could not advance the wave clock during timing.");
        long previous = Stopwatch.GetTimestamp();
        for (int i = 0; i < TimingFrames; i++)
        {
            await Draw();
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            previous = now;
            root.Poll();
            bakes.Poll();
        }
        RenderingServer.ForceSync();
        Sea.SetHillGpuTiming(false);
        SaveTiming(enabled, wall, root.Read(TimingFrames), bakes.Stamps.ToArray(), await SampleBuoyancyCost());
    }

    private void LockTimingView(HillRoute route)
    {
        // The streaming warmup uses wall time. Anchor both draws to the same position and level attitude afterwards.
        float height = Sea.TideLevel + route.crest_m;
        var position = Voyage.LocalPosition(new(route.crest_x, height, route.crest_z));
        float yaw = Mathf.Atan2(-route.Forward.X, -route.Forward.Y);
        Boat.Tie(position, yaw);
        _game.Player.SetControlled(false);
        _game.Player.TakeHelm(Boat.Seat, yaw, Mathf.DegToRad(1));
        Eye.ResetPhysicsInterpolation();
    }

    private async Task<double[]> SampleBuoyancyCost()
    {
        Vector4[] probes = Boat.GetMeta("float_probes").AsVector4Array();
        var samples = new double[72];
        var coords = new Vector2[probes.Length];
        for (int frame = 0; frame < samples.Length; frame++)
        {
            await Draw();
            for (int i = 0; i < probes.Length; i++)
                coords[i] = Xz(Boat.GlobalTransform * new Vector3(probes[i].X, probes[i].Y, probes[i].Z));
            long begin = Stopwatch.GetTimestamp();
            float total = 0f;
            foreach (Vector2 coord in coords) total += Sea.SampleVoyageHeight(coord);
            samples[frame] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            Require(float.IsFinite(total), "Non-finite water during eight-point buoyancy timing.");
        }
        return samples;
    }

    private void SaveTiming(bool enabled, double[] wall, ViewportGpuTimestamps.Stamp[] root, BakeStamp[] bakes, double[] cpu)
    {
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(root);
        var ids = root.Select(frame => frame.frame).ToHashSet();
        var gpu = root.Select(frame => (frame.end - frame.begin) / units).ToArray();
        var matched = bakes.Where(stamp => ids.Contains(stamp.frame)).ToArray();
        var compute = matched.Select(stamp => stamp.duration / units).ToArray();
        if (enabled) Require(compute.Length > 0, "Active field did not publish GPU bake timestamps.");
        var summary = new { wall = Stats(wall), root_gpu = Stats(gpu), eight_water_queries = Stats(cpu),
            compute = compute.Length == 0 ? null : Stats(compute), compute_ms_per_draw = compute.Sum() / root.Length };
        var pose = Eye.GetCameraTransform();
        Write("timing", new { enabled, summary, chart_eye = Point(ChartPoint(pose.Origin)),
            forward = Point(-pose.Basis.Z), up = Point(pose.Basis.Y), mesh_subdivisions = ((PlaneMesh)Sea.Mesh).SubdivideWidth,
            frames = root.Select((s, i) => new { rd_frame = s.frame, gpu_ms = gpu[i] }),
            bakes = matched.Select((s, i) => new { rd_frame = s.frame, gpu_ms = compute[i] }), wall_ms = wall,
            eight_water_queries_ms = cpu, video_bytes = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) });
        GD.Print($"Ocean hill timing ms: GPU {summary.root_gpu}, compute {summary.compute}, CPU eight queries {summary.eight_water_queries}.");
    }

    private static Distribution Stats(double[] values)
    {
        var sorted = values.Order().ToArray();
        double At(double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];
        return new(sorted.Length, At(0.5), At(0.95), At(0.99), sorted.Average());
    }

    private sealed class BakeCollector(RenderingDevice device)
    {
        internal readonly ConcurrentQueue<BakeStamp> Stamps = new();
        private ulong _previous = ulong.MaxValue;
        internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(Read));

        private void Read()
        {
            ulong frame = device.GetCapturedTimestampsFrame();
            if (_previous == frame) return;
            _previous = frame;
            ulong begin = 0;
            for (uint i = 0; i < device.GetCapturedTimestampsCount(); i++)
            {
                string name = device.GetCapturedTimestampName(i);
                if (name == OceanHillGpu.BeginMarker) begin = device.GetCapturedTimestampGpuTime(i);
                if (name != OceanHillGpu.EndMarker || begin == 0) continue;
                ulong end = device.GetCapturedTimestampGpuTime(i);
                if (end >= begin) Stamps.Enqueue(new(frame, end - begin));
                begin = 0;
            }
        }
    }
}
