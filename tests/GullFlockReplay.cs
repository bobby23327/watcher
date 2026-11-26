using Godot;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class GullFlockReplay : AsyncSceneTest
{
    private const double PhysicsStep = 1.0 / 24;
    private const int CruiseSteps = 2400, DepartureSteps = 1100, ReturnSteps = 180;
    private const int SnapshotSeed = 42179;
    private readonly record struct BirdPose(Vector3 Position, Vector3 Heading, Transform3D Placement,
        Transform3D Foot, Transform3D Wing, double ClipTime, float Fold, int Activity);
    private sealed record Rig(Node3D Root, Skeleton3D Bones, AnimationPlayer Player, MeshInstance3D Mesh, int Foot, int Wing, int Fold);
    private readonly BirdPose[] _poses = new BirdPose[Gulls.FlockSize];
    private readonly Rig[] _rigs = new Rig[Gulls.FlockSize];

    protected override async Task RunTest()
    {
        GD.Seed(SnapshotSeed);
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var flock = station.Ocean.Birds;
        flock.SetPhysicsProcess(false);
        var camera = new Camera3D { Position = new Vector3(4, 17, 22), Current = true };
        Root.AddChild(camera);
        camera.LookAt(new Vector3(0, 18, 0));
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        for (int i = 0; i < _rigs.Length; i++) _rigs[i] = ReadRig(flock, i);
        Measure(flock, "cruise", CruiseSteps, PhysicsStep);
        flock.EnvironmentRate = 0;
        Measure(flock, "pause", 32, PhysicsStep);
        flock.EnvironmentRate = 1;
        flock.SetDeparture(1);
        Measure(flock, "departure", DepartureSteps, PhysicsStep);
        flock.SetDeparture(0);
        flock.EnvironmentRate = 20;
        Measure(flock, "return", ReturnSteps, 1.0 / 60);
        station.Free();
        camera.Free();
        Quit();
    }

    private static Rig ReadRig(Gulls flock, int index)
    {
        var root = flock.GetNode<Node3D>($"Gull{index:D2}");
        var player = root.GetNode<AnimationPlayer>("AnimationPlayer");
        var bones = root.GetNode<Skeleton3D>("Plumage/Skeleton3D");
        var mesh = bones.GetNode<MeshInstance3D>("SilverGull");
        return new(root, bones, player, mesh, bones.FindBone("Toes_L"), bones.FindBone("HandWing_R"),
            mesh.FindBlendShapeByName("FoldedWing"));
    }

    private void Measure(Gulls flock, string phase, int steps, double delta)
    {
        var times = new double[steps];
        var before = flock.SweepStats;
        long allocated = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int frame = 0; frame < steps; frame++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            flock._PhysicsProcess(delta);
            times[frame] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            RecordFrame(flock, hash);
        }
        Array.Sort(times);
        var after = flock.SweepStats;
        GD.Print($"{phase} ticks={steps} exact={after.Exact - before.Exact} broad={after.BroadPhase - before.BroadPhase} " +
            $"us p50={Rank(times, 0.50):F2} p95={Rank(times, 0.95):F2} p99={Rank(times, 0.99):F2} " +
            $"allocated={allocated} SHA256={Convert.ToHexString(hash.GetHashAndReset())}");
    }

    private void RecordFrame(Gulls flock, IncrementalHash hash)
    {
        for (int i = 0; i < _rigs.Length; i++)
        {
            var bird = flock.Observe(i);
            var rig = _rigs[i];
            _poses[i] = new(bird.Position, bird.Heading, rig.Root.Transform,
                rig.Bones.GetBonePose(rig.Foot), rig.Bones.GetBonePose(rig.Wing),
                rig.Player.IsPlaying() ? rig.Player.CurrentAnimationPosition : 0, rig.Mesh.GetBlendShapeValue(rig.Fold), (int)bird.Mode);
        }
        hash.AppendData(MemoryMarshal.AsBytes(_poses.AsSpan()));
    }

    private static double Rank(double[] sorted, double quantile) => sorted[(int)Math.Ceiling(sorted.Length * quantile) - 1];
}
