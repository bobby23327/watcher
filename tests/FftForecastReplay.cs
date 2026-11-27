using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class FftForecastReplay : AsyncSceneTest
{
    private const int WarmupFrames = 20;
    private const int MeasuredFrames = 192;
    private const int ReferenceFrames = 72;
    private const int TimingRounds = 4;
    private const int PatrolHz = 60;
    private const int MinimumFastAdvance = 4;
    private const int FastAdvanceRange = 8;
    private const float Subtick = 0.375f;
    private const float StormAmplitude = FftSea.NominalStormScale;
    private const float CalmAmplitude = 0.009f;
    private enum Cadence { Normal, Accelerated }

    protected override Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 1) throw new ArgumentException("Supply one expected SHA-256, or omit it to record a reference.");
        var digest = HashPublishedSea();
        if (args.Length == 1 && !digest.Equals(args[0], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"FFT publication changed. Expected {args[0]}, observed {digest}.");
        GD.Print($"FFT_FORECAST_PARITY frames={ReferenceFrames} SHA256={digest}");
        for (int run = 0; run < TimingRounds; run++)
        {
            TimeReplay(Cadence.Normal);
            TimeReplay(Cadence.Accelerated);
        }
        Quit();
        return Task.CompletedTask;
    }

    private string HashPublishedSea()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var sea = MakeSea();
        float clock = 0;
        int tick = 0;
        try
        {
            for (int frame = 0; frame < ReferenceFrames; frame++)
            {
                tick = ReferenceTick(tick, frame);
                float next = TickTime(tick);
                if (next < clock) sea.UpdateField(next, new(0.81f, 0), 1.7f);
                else
                {
                    Forcing(sea, frame);
                    Advance(sea, next, next - clock);
                }
                clock = next;
                AppendPublishedSea(hash, sea);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { sea.Free(); }
    }

    private static int ReferenceTick(int previous, int frame) => frame switch
    {
        20 or 34 => previous + 1,
        27 => previous + 2,
        36 => previous - 11,
        44 or 51 => previous,
        >= 38 and < 53 => previous + 1,
        _ => previous + FastTickAdvance(frame),
    };

    private void TimeReplay(Cadence mode)
    {
        var sea = MakeSea();
        using var process = Process.GetCurrentProcess();
        var samples = new double[MeasuredFrames];
        var jobs = new JobCounter();
        float clock = 0;
        try
        {
            for (int frame = -WarmupFrames; frame < 0; frame++) Step(sea, mode, frame, ref clock);
            jobs.Read(sea);
            TimeSpan cpuStart = process.TotalProcessorTime;
            long wallStart = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < samples.Length; frame++)
            {
                samples[frame] = Step(sea, mode, frame, ref clock);
                jobs.Read(sea);
            }
            sea.Free();
            var cpuMs = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
            var wallMs = Stopwatch.GetElapsedTime(wallStart).TotalMilliseconds;
            Array.Sort(samples);
            GD.Print($"FFT_FORECAST_TIMING case={mode} frames={samples.Length} band_jobs={jobs.Count} p50_ms={Percentile(samples, 0.5):F3} p95_ms={Percentile(samples, 0.95):F3} cpu_ms={cpuMs:F2} wall_ms={wallMs:F2}");
        }
        finally { if (GodotObject.IsInstanceValid(sea)) sea.Free(); }
    }

    private FftSea MakeSea()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        sea.Setup(Vector2.Right);
        return sea;
    }

    private static double Step(FftSea sea, Cadence mode, int frame, ref float clock)
    {
        Forcing(sea, frame);
        float next = mode == Cadence.Normal ? clock + 1f / PatrolHz : clock + FastTickAdvance(frame) / FftSea.SnapshotHz;
        long started = Stopwatch.GetTimestamp();
        Advance(sea, next, next - clock);
        clock = next;
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private static float TickTime(int tick) => (tick + Subtick) / FftSea.SnapshotHz;

    private static int FastTickAdvance(int frame) => MinimumFastAdvance + Math.Abs(frame) % FastAdvanceRange;

    private static void Forcing(FftSea sea, int frame) =>
        sea.SetAirVelocity(Vector2.FromAngle(frame * 0.031f) * (21f + 1.7f * Mathf.Sin(frame * 0.07f)));

    private static void Advance(FftSea sea, float next, float elapsed) =>
        sea.AdvanceField(next, elapsed, new(0.87f, 0), StormAmplitude, CalmAmplitude);

    private static double Percentile(double[] sorted, double fraction) => sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];

    private static void AppendPublishedSea(IncrementalHash hash, FftSea sea)
    {
        foreach (var field in new[] { "_lower", "_upper" })
        {
            var frame = Field(sea, field);
            foreach (var band in new[] { "Swell", "Chop" })
            {
                var samples = (Vector4[])Property(Property(frame, band), "Samples");
                hash.AppendData(MemoryMarshal.AsBytes(samples.AsSpan()));
            }
        }
        Span<Vector3> query = stackalloc Vector3[2];
        query[0] = sea.SampleDisplacement(new(-77, 2), 0.7f);
        query[1] = sea.SampleOrbitalVelocity(new(12, 5), 2.1f);
        hash.AppendData(MemoryMarshal.AsBytes(query));
    }

    private static object Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner)
        ?? throw new MissingFieldException(owner.GetType().Name, name);

    private static object Property(object owner, string name) =>
        owner.GetType().GetProperty(name)?.GetValue(owner) ?? throw new MissingMemberException(owner.GetType().Name, name);

    private sealed class JobCounter
    {
        private readonly Dictionary<object, Task> _last = new();
        internal int Count { get; private set; }

        internal void Read(FftSea sea)
        {
            foreach (var frame in (Array)Field(sea, "_slots"))
            {
                if (frame == null) continue;
                Record(Property(frame, "Swell"));
                Record(Property(frame, "Chop"));
            }
        }

        private void Record(object tile)
        {
            var job = (Task)Property(tile, "Calculation");
            if (_last.TryGetValue(tile, out Task previous) && !ReferenceEquals(previous, job)) Count++;
            _last[tile] = job;
        }
    }
}
