using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperSoleOutlineTest : AsyncSceneTest
{
    private const string SkinPath = "res://game/keeper/keeper_skin.glb";
    private const float SoleBandMeters = .060f, HeightToleranceMeters = .0000001f;
    private const int HalfTurnDegrees = 180, SamplesPerDegree = 4;
    private const int WarmupSweeps = 16, MeasuredSweeps = 96;
    private enum Scan { Vertices, Outline }

    protected override Task RunTest()
    {
        var feet = LoadSoles();
        var pitches = SamplePitches();
        foreach (var foot in feet) CheckParity(foot, pitches);
        if (OS.GetCmdlineUserArgs().Contains("--benchmark")) Benchmark(feet, pitches);
        GD.Print("Keeper sole outline passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static BootSole[] LoadSoles()
    {
        using var skin = ResourceLoader.Load<PackedScene>(SkinPath)
            ?? throw new FileNotFoundException("The keeper skin scene could not be loaded.", SkinPath);
        var model = skin.Instantiate();
        try
        {
            var rig = model.GetNodeOrNull<Skeleton3D>("Skeleton3D")
                ?? throw new InvalidDataException("The keeper skin is missing its skeleton.");
            var mesh = rig.GetNodeOrNull<MeshInstance3D>("Uniform")?.Mesh
                ?? throw new InvalidDataException("The keeper skeleton is missing its uniform mesh.");
            if (mesh.GetSurfaceCount() == 0) throw new InvalidDataException("The uniform mesh has no surfaces.");
            using var surface = mesh.SurfaceGetArrays(0);
            var vertices = surface[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            return [ReadSole(rig, vertices, KeeperHand.Left), ReadSole(rig, vertices, KeeperHand.Right)];
        }
        finally { model.Free(); }
    }

    private static BootSole ReadSole(Skeleton3D rig, Vector3[] vertices, KeeperHand side)
    {
        bool left = side == KeeperHand.Left;
        int boot = KeeperBody.RequireBone(rig, left ? "BootL" : "BootR");
        var ankle = rig.GetBoneGlobalRest(boot).Origin;
        var sole = vertices.Where(p => p.Y < SoleBandMeters && (left ? p.X < 0f : p.X > 0f))
            .Select(p => p - ankle).ToArray();
        if (sole.Length == 0) throw new InvalidDataException($"The uniform has no {side} sole vertices.");
        return new(side, sole, KeeperSoleOutline.Create(sole));
    }

    private static Basis[] SamplePitches()
    {
        const int HalfTurnSamples = HalfTurnDegrees * SamplesPerDegree;
        var pitches = new Basis[2 * HalfTurnSamples + 1];
        for (int index = 0; index < pitches.Length; index++)
            pitches[index] = new(Vector3.Right, Mathf.DegToRad(PitchDegrees(index)));
        return pitches;
    }

    private static float PitchDegrees(int index) => (float)index / SamplesPerDegree - HalfTurnDegrees;

    private static void CheckParity(BootSole foot, Basis[] pitches)
    {
        float maximumError = 0f;
        for (int index = 0; index < pitches.Length; index++)
        {
            var pitch = pitches[index];
            float reference = MinimumVertexY(foot.Vertices, pitch);
            float projected = KeeperSoleOutline.MinimumY(foot.Outline, pitch);
            float error = Mathf.Abs(projected - reference);
            if (!float.IsFinite(error) || error > HeightToleranceMeters)
                throw new InvalidDataException($"{foot.Side} boot at {PitchDegrees(index):F2}° has minimum Y " +
                    $"{projected:G9} m versus {reference:G9} m from the uniform vertices.");
            maximumError = Mathf.Max(maximumError, error);
        }
        GD.Print(FormattableString.Invariant(
            $"{foot.Side} sole {foot.Vertices.Length} vertices, {foot.Outline.Length} outline points, {pitches.Length} pitches, max error {maximumError:G9} m."));
    }

    private static float MinimumVertexY(Vector3[] sole, Basis pitch)
    {
        float bottom = float.PositiveInfinity;
        foreach (var vertex in sole)
            bottom = Mathf.Min(bottom, (pitch * vertex).Y);
        return bottom;
    }

    private static void Benchmark(BootSole[] feet, Basis[] pitches)
    {
        Sweep(feet, pitches, Scan.Vertices, WarmupSweeps);
        Sweep(feet, pitches, Scan.Outline, WarmupSweeps);
        Scan[] order = [Scan.Vertices, Scan.Outline, Scan.Outline, Scan.Vertices];
        int calls = feet.Length * pitches.Length * MeasuredSweeps;
        GD.Print($"Sole scan benchmark, {WarmupSweeps} warmup sweeps per algorithm, {calls} calls per pass.");
        for (int index = 0; index < order.Length; index++)
        {
            var scan = order[index];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            double checksum = Sweep(feet, pitches, scan, MeasuredSweeps);
            var elapsed = Stopwatch.GetElapsedTime(start);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            double nsPerCall = elapsed.TotalNanoseconds / calls;
            double bytesPerCall = (double)bytes / calls;
            GD.Print(FormattableString.Invariant(
                $"Pass {index + 1} {scan}, {nsPerCall:F1} ns/call, {bytesPerCall:F3} B/call ({bytes} B total), checksum {checksum:G14}."));
        }
    }

    private static double Sweep(BootSole[] feet, Basis[] pitches, Scan scan, int sweeps)
    {
        double checksum = 0;
        for (int repeat = 0; repeat < sweeps; repeat++)
        {
            foreach (var foot in feet)
            {
                foreach (var pitch in pitches)
                    checksum += scan == Scan.Vertices ? MinimumVertexY(foot.Vertices, pitch)
                        : KeeperSoleOutline.MinimumY(foot.Outline, pitch);
            }
        }
        return checksum;
    }

    private readonly record struct BootSole(KeeperHand Side, Vector3[] Vertices, Vector2[] Outline);
}
