using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class RainSplashSubmissionTest : AsyncSceneTest
{
    private enum Submission { Individual, Sparse, Bulk }
    private const int Capacity = 1024;
    private const int Stride = 16;
    private readonly Transform3D[] _poses = new Transform3D[Capacity];
    private readonly float[] _buffer = new float[Capacity * Stride];
    private readonly RainSplashes.SlotOwner[] _owners = new RainSplashes.SlotOwner[Capacity];
    private readonly ImpactSurface[] _surfaces = new ImpactSurface[2];

    protected override Task RunTest()
    {
        VerifyMovingSurface();
        for (int i = 0; i < _surfaces.Length; i++)
        {
            var deck = new MeshInstance3D { Mesh = new BoxMesh() };
            Root.AddChild(deck);
            _surfaces[i] = new ImpactSurface(deck, i != 0);
            _surfaces[i].CaptureFrames(1, Transform3D.Identity);
        }
        for (int i = 0; i < Capacity; i++) _poses[i] = Pose(i);
        using var mesh = NewMesh();
        VerifySlots(mesh);
        VerifyLifetime();
        VerifyPausedDeck(mesh);
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--timing") >= 0) Measure(mesh);
        foreach (var surface in _surfaces) surface.Owner.Free();
        GD.Print("Rain splash surface frames, lifetime, camera radius, slot order, packing and pause passed.");
        Quit();
        return Task.CompletedTask;
    }

    private void VerifyMovingSurface()
    {
        var deck = new MeshInstance3D { Mesh = new BoxMesh() };
        Root.AddChild(deck);
        var surface = new ImpactSurface(deck, true);
        for (int tick = 1; tick < 13; tick++)
        {
            deck.Transform = Pose(tick);
            var splashInverse = Pose(tick + 3).AffineInverse();
            surface.CaptureFrames((ulong)tick, splashInverse);
            for (int i = 0; i < 17; i++)
            {
                var local = Pose(i);
                Require(surface.WorldPoint(local.Origin, (ulong)tick, splashInverse) == deck.ToGlobal(local.Origin), "Moving-deck radius input changed.");
                Require(surface.SplashFrame * local == splashInverse * deck.GlobalTransform * local, "Instance transform changed.");
            }
        }
        deck.Free();
    }

    private static Transform3D Pose(int i)
    {
        var basis = Basis.FromEuler(new Vector3(i * 0.019f, i * 0.021f, i * 0.013f));
        return new Transform3D(basis.Scaled(new Vector3(2, 1.75f, 0.9f)), new Vector3(i * 0.4f, -i * 0.1f, i * 0.17f));
    }

    private void VerifySlots(MultiMesh mesh)
    {
        using var reference = NewMesh();
        int[] occupancy = [0, 8, RainSplashes.BulkThreshold - 1, RainSplashes.BulkThreshold, 1024, 384, 3, 0, 110, 500];
        var slots = MemoryMarshal.Cast<float, RainSplashes.InstanceData>(_buffer);
        Require(slots.Length == Capacity, "Unexpected Godot 3D transform/custom buffer stride.");
        for (int step = 0; step < occupancy.Length; step++)
        {
            int count = occupancy[step];
            bool bulk = count >= RainSplashes.BulkThreshold;
            for (int i = 0; i < count; i++)
            {
                int source = (count - i + step) % Capacity;
                var custom = new Color(step * 0.01f, source % 2, source / 1024f, 1);
                var hit = new RainSplashes.Strike((ulong)(source + 1), _surfaces[source % 2], _poses[source], custom.R, custom.B);
                reference.SetInstanceTransform(i, _poses[source]);
                reference.SetInstanceCustomData(i, custom);
                Require(RainSplashes.StageStrike(mesh, i, ref _owners[i], ref slots[i], hit, bulk), "Missed updated slot.");
                Require(!RainSplashes.StageStrike(mesh, i, ref _owners[i], ref slots[i], hit, bulk), "Paused slot was resubmitted.");
                VerifyLayout(i, _poses[source], custom);
            }
            if (bulk) mesh.Buffer = _buffer;
            if (RenderingServer.GetRenderingDevice() != null) VerifyRenderBuffer(mesh, reference, count);
        }
    }

    private void VerifyLifetime()
    {
        var expected = new List<RainSplashes.Strike>();
        foreach (float x in new[] { 0f, 7f, 7.0001f, -7f, -7.0001f, 0.5f })
        foreach (float age in new[] { 0f, 0.263f, 0.28f })
        {
            int id = expected.Count + 1;
            var local = Transform3D.Identity.Translated(Vector3.Right * x);
            expected.Add(new RainSplashes.Strike((ulong)id, _surfaces[id % 2], local, age, id * 0.01f));
        }
        var actual = new List<RainSplashes.Strike>(expected);
        ulong step = 10;
        foreach (float dt in new[] { 0f, 1f / 60, 0f, 20f / 60 })
        {
            var eye = (step == 12 ? 0.12f : 0) * Vector3.Right;
            _surfaces[1].Owner.Position = (step == 11 ? 0.1f : 0) * Vector3.Right;
            for (int i = expected.Count - 1; i >= 0; i--)
            {
                var hit = expected[i];
                float age = hit.Age + dt;
                if (age >= 0.28f || hit.Surface.Owner.ToGlobal(hit.Local.Origin).DistanceSquaredTo(eye) > 49f)
                { expected[i] = expected[^1]; expected.RemoveAt(expected.Count - 1); }
                else expected[i] = hit with { Age = age };
            }
            RainSplashes.AdvanceStrikes(actual, dt, eye, step++, Transform3D.Identity);
            Require(actual.Count == expected.Count, "Lifetime/radius count differs.");
            for (int i = 0; i < actual.Count; i++) Require(actual[i] == expected[i], "Swap-removal order or age differs.");
        }
    }

    private void VerifyPausedDeck(MultiMesh mesh)
    {
        var surface = _surfaces[1];
        var slots = MemoryMarshal.Cast<float, RainSplashes.InstanceData>(_buffer);
        var hit = new RainSplashes.Strike(5001, surface, Pose(3), 0.22f, 0.69f);
        ulong step = 20;
        foreach (bool bulk in new[] { false, true })
        {
            surface.Owner.Transform = Pose((int)step);
            surface.CaptureFrames(step++, Transform3D.Identity);
            Require(RainSplashes.StageStrike(mesh, 0, ref _owners[0], ref slots[0], hit, bulk), "Deck motion was missed when age did not advance.");
            VerifyLayout(0, surface.Owner.GlobalTransform * hit.Local, new Color(hit.Age, 1, hit.Seed, 1));
        }
        surface.Owner.Transform = Transform3D.Identity;
        surface.CaptureFrames(step, Transform3D.Identity);
    }

    private void VerifyLayout(int i, Transform3D pose, Color custom)
    {
        for (int row = 0; row < 3; row++)
        {
            int offset = i * Stride + row * 4;
            Require(_buffer[offset] == pose.Basis.X[row] && _buffer[offset + 1] == pose.Basis.Y[row]
                && _buffer[offset + 2] == pose.Basis.Z[row] && _buffer[offset + 3] == pose.Origin[row], "Transposed instance row.");
        }
        for (int c = 0; c < 4; c++) Require(_buffer[i * Stride + 12 + c] == custom[c], "Custom channel changed.");
    }

    private static void VerifyRenderBuffer(MultiMesh actual, MultiMesh expected, int count)
    {
        for (int i = 0; i < count; i++)
            Require(actual.GetInstanceTransform(i) == expected.GetInstanceTransform(i)
                && actual.GetInstanceCustomData(i) == expected.GetInstanceCustomData(i), "Renderer readback differs from individual setters.");
    }

    private static MultiMesh NewMesh() => new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        UseCustomData = true, Mesh = new BoxMesh(), InstanceCount = Capacity };

    private void Measure(MultiMesh mesh)
    {
        foreach (int count in new[] { 8, 32, 64, 128, 256, 1024 })
        {
            foreach (var mode in Enum.GetValues<Submission>()) Benchmark(mesh, count, mode, 32);
            var baseline = Benchmark(mesh, count, Submission.Individual, 500);
            var sparse = Benchmark(mesh, count, Submission.Sparse, 500);
            var bulk = Benchmark(mesh, count, Submission.Bulk, 500);
            GD.Print($"Rain submission count={count} mean_us original={baseline:F2} sparse={sparse:F2} bulk={bulk:F2}");
        }
    }

    private double Benchmark(MultiMesh mesh, int count, Submission mode, int iterations)
    {
        var slots = MemoryMarshal.Cast<float, RainSplashes.InstanceData>(_buffer);
        var start = Stopwatch.GetTimestamp();
        for (int tick = 0; tick < iterations; tick++)
        {
            for (int i = 0; i < count; i++)
            {
                var custom = new Color(tick * 0.0002f, i % 2, i / 1024f, 1);
                var hit = new RainSplashes.Strike((ulong)(i + 1), _surfaces[i % 2], _poses[i], custom.R, custom.B);
                if (mode == Submission.Individual)
                {
                    mesh.SetInstanceTransform(i, hit.Surface.SplashFrame * hit.Local);
                    mesh.SetInstanceCustomData(i, custom);
                }
                else RainSplashes.StageStrike(mesh, i, ref _owners[i], ref slots[i], hit, mode == Submission.Bulk);
            }
            if (mode == Submission.Bulk) mesh.Buffer = _buffer;
        }
        return Stopwatch.GetElapsedTime(start).TotalMicroseconds / iterations;
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
