using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class CoastalSimulationReplay : AsyncSceneTest
{
    private const int WaveSnapshots = 120;
    private const int BridgeTicks = 768;
    private const int WarmupWaves = 24;
    private const int WarmupBridge = 60;
    private const int RateWindowTicks = BridgeTicks / 3;
    private const float FastEnvironmentRate = 20f;
    private const float FixedStep = 1f / 60f;
    private static readonly FieldInfo Latest = typeof(WaveParticlesField).GetField("_next", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(WaveParticlesField), "_next");

    protected override Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length != 0 && args.Length != 2)
            throw new ArgumentException("Supply the wave and bridge reference SHA-256 digests together.");
        var waves = ReplayWaves();
        var bridge = ReplayBridge();
        GD.Print($"Wave snapshots {WaveSnapshots}, median {Median(waves.Samples.AsSpan()):F3} ms, SHA-256 {waves.Digest}.");
        var ticks = bridge.Samples.AsSpan();
        GD.Print($"Bridge ticks {BridgeTicks}, median at 1×/20×/pause {Median(ticks[..RateWindowTicks]):F3}/{Median(ticks.Slice(RateWindowTicks, RateWindowTicks)):F3}/{Median(ticks[(2 * RateWindowTicks)..]):F3} ms, SHA-256 {bridge.Digest}.");
        if (args.Length == 2 && (!Same(args[0], waves.Digest) || !Same(args[1], bridge.Digest)))
            throw new InvalidDataException("The candidate's coastal simulation diverged from the reference.");
        Quit();
        return Task.CompletedTask;
    }

    private static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static double Median(Span<double> samples)
    {
        samples.Sort();
        return (samples[samples.Length / 2 - 1] + samples[samples.Length / 2]) * 0.5;
    }

    private static (string Digest, double[] Samples) ReplayWaves()
    {
        var bed = CoastTestSurvey.Load();
        using var solver = new WaveParticlesSolver();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var durations = new double[WaveSnapshots];
        var wall = new WaveBarrierSegments([(new(-33, 17), new(30, 35))]);
        solver.Start(Vector2.Right, bed);
        for (int index = -WarmupWaves; index < WaveSnapshots; index++)
        {
            var heading = Vector2.FromAngle(index * 0.019f);
            var population = index == WaveSnapshots / 2 ? WaveParticlesSolver.Population.ReformAfterCalm : WaveParticlesSolver.Population.Continue;
            var barriers = index >= WaveSnapshots / 2 ? wall : WaveBarrierSegments.Empty;
            var rise = index >= WaveSnapshots / 2 ? 5.5f : 0f;
            int steps = index % 2 == 0 ? 5 : 1;
            long start = Stopwatch.GetTimestamp();
            solver.PrepareSteps(Vector2.Right, population, heading, 1.55f, steps, rise, barriers, Mathf.Sin(index * 0.021f));
            solver.Field.PublishSnapshot();
            if (index < 0) continue;
            durations[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var atlas = (float[])Latest.GetValue(solver.Field) ?? throw new InvalidDataException("Missing atlas.");
            hash.AppendData(MemoryMarshal.AsBytes(atlas.AsSpan()));
        }
        return (Convert.ToHexString(hash.GetHashAndReset()), durations);
    }

    private (string Digest, double[] Samples) ReplayBridge()
    {
        var bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var durations = new double[BridgeTicks];
        Root.AddChild(bridge);
        bridge.SetPhysicsProcess(false);
        var contacts = bridge.FindChildren("*", "CollisionShape3D", true, false);
        var pivots = bridge.FindChildren("Plank*", "Node3D", true, false);
        if (contacts.Count == 0 || pivots.Count == 0)
            throw new InvalidDataException("The bridge scene needs its generated contacts and planks.");
        for (int index = -WarmupBridge; index < BridgeTicks; index++)
        {
            bridge.EnvironmentRate = index < RateWindowTicks ? 1f : index < 2 * RateWindowTicks ? FastEnvironmentRate : 0f;
            bridge.SetWind(new HorizontalWind(161f + index * 0.16f, 20f));
            if (index % 17 == 0) bridge.PlantFoot(bridge.SampleDeckPosition(0.324f), 0.92f);
            long start = Stopwatch.GetTimestamp();
            bridge._PhysicsProcess(FixedStep);
            if (index < 0) continue;
            durations[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            foreach (Node item in contacts)
            {
                var shape = (CollisionShape3D)item;
                if (shape.Shape is CapsuleShape3D capsule) Hash(hash, capsule.Height);
                Hash(hash, shape.GlobalTransform);
            }
            foreach (Node item in pivots) Hash(hash, ((Node3D)item).Transform);
        }
        bridge.Free();
        return (Convert.ToHexString(hash.GetHashAndReset()), durations);
    }

    private static void Hash<T>(IncrementalHash hash, T value) where T : unmanaged
    {
        ReadOnlySpan<T> item = new(in value);
        hash.AppendData(MemoryMarshal.AsBytes(item));
    }
}
