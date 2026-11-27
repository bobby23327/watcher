using Godot;
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class ShoreBreakerChartReplay : AsyncSceneTest
{
    private const int FramesPerSurvey = 128;
    private const int Seed = 40352;
    private static readonly Vector2 Beach = new(-5, 33.5f);
    private readonly record struct Observation(Vector2 Eye, double Seconds, float Tide, float Forcing, Vector2 Heading);

    protected override Task RunTest()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args.Length > 1) throw new ArgumentException("Supply at most one reference SHA-256 for the ribbon counts and foam.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var ribbons = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true };
        var field = new CrestFrontField();
        var image = CpuImage(field);
        var bed = CoastTestSurvey.LoadFormer();
        int segments = ReplaySurvey(bed, 0, WaveBarrierSegments.Empty, ribbons, field, image, hash);
        segments += ReplaySurvey(bed, 5.5f, WaveBarrierSegments.Empty, ribbons, field, image, hash);
        var wall = new WaveBarrierSegments([(new(-32, 17), new(30, 35))]);
        segments += ReplaySurvey(bed, 0, wall, ribbons, field, image, hash);
        string digest = Convert.ToHexString(hash.GetHashAndReset());
        if (segments == 0 || args.Length == 1 && !digest.Equals(args[0], StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Shore ribbon replay mismatch. {segments} segments, SHA-256 {digest}.");
        GD.Print($"Shore ribbon replay: {3 * FramesPerSurvey} frames, {segments} segments, counts + RG8 SHA-256 {digest}.");
        Quit();
        return Task.CompletedTask;
    }

    private static Image CpuImage(CrestFrontField field)
    {
        // The headless rendering server cannot read back GPU textures. The image passed to Update contains the same RG8 bytes.
        var image = typeof(CrestFrontField).GetField("_image", BindingFlags.Instance | BindingFlags.NonPublic);
        return image?.GetValue(field) as Image ?? throw new MissingFieldException(nameof(CrestFrontField), "_image");
    }

    private static int ReplaySurvey(CoastalBathymetry bed, float rise, WaveBarrierSegments barriers, MultiMesh ribbons,
        CrestFrontField field, Image image, IncrementalHash hash)
    {
        var train = new ShoreBreakerTrain();
        train.Survey(bed, rise, barriers);
        var random = new Random(Seed);
        int segments = 0;
        Span<int> count = stackalloc int[1];
        for (int index = 0; index < FramesPerSurvey; index++)
        {
            var pose = Observe(index, rise, random);
            field.Begin(pose.Eye);
            count[0] = train.Chart.Draw(ribbons, field, pose.Eye, pose.Seconds, pose.Tide, pose.Forcing, pose.Heading);
            field.Publish(1);
            hash.AppendData(MemoryMarshal.AsBytes(count));
            hash.AppendData(image.GetData());
            segments += count[0];
        }
        return segments;
    }

    private static Observation Observe(int index, float rise, Random random)
    {
        var eye = (index % 8) switch
        {
            0 => Beach,
            1 => Vector2.Zero,
            2 => new Vector2(300, -350),
            3 => new Vector2(-111 + index % 28, 40.5f),
            4 => new Vector2(-12.5f, 33.5f + index / 170f),
            _ => new Vector2(random.NextSingle() * 310 - 155, random.NextSingle() * 310 - 155),
        };
        float tide = (float)Math.Sin(index / 32.0) * 2 - rise * 0.1f;
        float forcing = index % 11 == 0 ? 0 : 0.03f + random.NextSingle() * 2;
        double seconds = index % 17 == 0 ? 5001.25 : index * 0.173;
        return new(eye, seconds, tide, forcing, index % 9 == 0 ? Vector2.Zero : Vector2.FromAngle(index * 0.02f));
    }
}
