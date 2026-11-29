using Godot;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class WaveParticleUploadTest : AsyncSceneTest
{
    private const int Side = WaveParticlesField.GridSize;
    private const int WarmupCalls = 64;
    private const int SampleCalls = 300;
    private const int MaxManagedBytesPerWindow = 1024;
    private static readonly FieldInfo Staging = typeof(WaveParticlesField).GetField("_staging",
        BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(nameof(WaveParticlesField), "_staging");

    protected override Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--worker-failure") >= 0) VerifyWorkerFailure();
        else if (Array.IndexOf(args, "--allocations") >= 0) MeasureUploads();
        else VerifyTexture();
        Quit();
        return Task.CompletedTask;
    }

    private void VerifyWorkerFailure()
    {
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(sea);
        sea.SetProcess(false);
        var waves = sea.GetNode<WaveParticles>("WaveParticles");
        var bed = waves.Bed;
        var solver = ReadPrivateField<WaveParticlesSolver>(waves, "_solver");
        var earlier = ReadPrivateField<float[]>(solver.Field, "_previous");
        var later = ReadPrivateField<float[]>(solver.Field, "_next");
        var rays = ReadPrivateField<WaveParticlesRay[]>(solver, "_rays");
        rays[3].Center = new(float.NaN, 0f);
        float tick = WaveParticlesSolver.StepSeconds;
        waves.UpdateField(tick, Vector2.Zero);
        Task.WhenAny(ReadPrivateField<Task>(waves, "_pendingSnapshot")).GetAwaiter().GetResult();
        ExpectFailure<ArgumentOutOfRangeException>(() => waves.UpdateField(2f * tick, Vector2.Zero));
        if (!ReferenceEquals(earlier, ReadPrivateField<float[]>(solver.Field, "_previous")) ||
            !ReferenceEquals(later, ReadPrivateField<float[]>(solver.Field, "_next")))
            throw new InvalidDataException("A failed wave worker replaced one of the published grids.");
        using var material = new ShaderMaterial();
        ExpectFailure<InvalidOperationException>(() => waves.HeightAt(Vector2.Zero));
        ExpectFailure<InvalidOperationException>(() => waves.BindTo(material));
        waves.Setup(Vector2.Right, bed, 0f);
        if (!float.IsFinite(waves.HeightAt(Vector2.Zero)))
            throw new InvalidDataException("Reinitialization failed to restore the coastal particle field.");
        sea.Free();
        GD.Print("Coastal wave worker exception propagated without swapping published grids; reinitialization passed.");
    }

    private static T ReadPrivateField<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner) as T
        ?? throw new MissingFieldException(owner.GetType().Name, name);

    private static void ExpectFailure<T>(Action attempt) where T : Exception
    {
        try { attempt(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void MeasureUploads()
    {
        using var field = new WaveParticlesField();
        for (int revision = 1; revision <= 3; revision++) Publish(field, Pattern(revision));
        PublishRotatingGrids(field, WarmupCalls);
        long start = GC.GetAllocatedBytesForCurrentThread();
        PublishRotatingGrids(field, SampleCalls);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        GD.Print($"Wave upload measured {SampleCalls} publications, {bytes} managed B, {(double)bytes / SampleCalls:F2} B/publication.");
        if (bytes > MaxManagedBytesPerWindow)
            throw new InvalidDataException("Hot wave upload exceeded its managed allocation budget.");
    }

    private static void PublishRotatingGrids(WaveParticlesField field, int count)
    {
        for (int i = 0; i < count; i++)
        {
            field.PublishSnapshot();
            field.Upload();
        }
    }

    private static void VerifyTexture()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Texture readback requires a rendering device. Use --allocations for the upload benchmark.");
        using var field = new WaveParticlesField();
        using var other = new WaveParticlesField();
        var empty = new float[Side * Side];
        var earlier = Pattern(1);
        var later = Pattern(2);
        field.Upload();
        using var texture = field.Texture;
        CheckLayers(texture, empty, empty);
        Publish(field, earlier);
        CheckLayers(texture, empty, earlier);
        Publish(field, later);
        Publish(other, Pattern(3));
        using var otherTexture = other.Texture;
        CheckLayers(texture, earlier, later);
        field.ClearVisible();
        field.Upload();
        CheckLayers(texture, empty, empty);
        Publish(field, later);
        CheckLayers(texture, empty, later);
        CheckLayers(otherTexture, empty, Pattern(3));
        if (!ReferenceEquals(texture, field.Texture)) throw new InvalidDataException("Wave texture changed identity on update.");
        GD.Print($"Wave upload verified six pairs of {Side}×{Side} R32F layers, including clear, resume and instance isolation.");
    }

    private static float[] Pattern(int revision)
    {
        var layer = new float[Side * Side];
        for (int i = 0; i < layer.Length; i++) layer[i] = ((i * 11) % 113 - 56) * 0.015625f + revision;
        return layer;
    }

    private static void Publish(WaveParticlesField field, float[] values)
    {
        // Fill the worker-owned grid directly so the upload oracle is independent of the wave solver.
        var staging = (float[])Staging.GetValue(field) ?? throw new InvalidOperationException("Wave staging grid is missing.");
        values.CopyTo(staging, 0);
        field.PublishSnapshot();
        field.Upload();
    }

    private static void CheckLayers(ImageTexture texture, float[] previous, float[] next)
    {
        using var image = texture.GetImage();
        if (image.GetFormat() != Image.Format.Rf || image.GetSize() != new Vector2I(Side, Side * 2) || image.HasMipmaps())
            throw new InvalidDataException("Wave atlas format, size or mipmaps changed.");
        ReadOnlySpan<byte> bytes = image.GetData();
        int layerBytes = Side * Side * sizeof(float);
        if (!bytes[..layerBytes].SequenceEqual(MemoryMarshal.AsBytes(previous.AsSpan())) ||
            !bytes[layerBytes..].SequenceEqual(MemoryMarshal.AsBytes(next.AsSpan())))
            throw new InvalidDataException("Wave atlas differs from its two published grids.");
    }
}
