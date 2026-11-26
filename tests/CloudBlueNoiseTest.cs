using Godot;
using System;
using System.Threading.Tasks;

public partial class CloudBlueNoiseTest : AsyncSceneTest
{
    private const int TileSide = 32;
    private const int Slices = 32;
    private const int SliceColumns = 8;
    private const int RankLevels = 256;
    private const int SettleFrames = 8;
    private const float MaximumLowFrequencyPower = 0.55f;

    protected override async Task RunTest()
    {
        VerifyCursor();
        VerifyAtlas();
        if (RenderingServer.GetRenderingDevice() != null) await VerifyVisibleModes();
        Quit();
    }

    private static void VerifyCursor()
    {
        var cursor = new CloudBlueNoise.Cursor(0, 0f);
        int period = Slices * CloudBlueNoise.CheckerboardPhases;
        for (int frame = 1; frame <= period; frame++)
        {
            cursor = cursor.Advance(frame);
            Check(cursor.Slice == frame / CloudBlueNoise.CheckerboardPhases % Slices,
                "Cloud blue noise must advance one slice per complete checkerboard cycle.");
            Check(cursor.Advance(frame) == cursor, "A frozen cloud clock must retain the same blue-noise slice.");
        }
    }

    private static void VerifyAtlas()
    {
        using var image = CloudBlueNoise.Atlas.GetImage();
        if (image == null || image.IsEmpty()) throw new InvalidOperationException("Cloud blue noise atlas has no pixels.");
        var values = new float[Slices, TileSide, TileSide];
        var histogram = new int[RankLevels];
        for (int t = 0; t < Slices; t++)
        for (int y = 0; y < TileSide; y++)
        for (int x = 0; x < TileSide; x++)
        {
            int rank = Mathf.RoundToInt(image.GetPixel(x + t % SliceColumns * TileSide,
                y + t / SliceColumns * TileSide).R * (RankLevels - 1));
            histogram[rank]++;
            values[t, y, x] = rank < RankLevels / 2 ? -0.5f : 0.5f;
        }
        foreach (int occurrences in histogram)
            Check(occurrences == values.Length / RankLevels, "Cloud blue noise rank coverage changed on import.");
        float spatial = SpatialPower(values);
        float temporal = TemporalPower(values);
        GD.Print($"Cloud blue noise normalized low-frequency power (space/time): {spatial:F3}/{temporal:F3}.");
        Check(Mathf.Max(spatial, temporal) < MaximumLowFrequencyPower,
            "The cloud noise tile must suppress low frequencies in both space and time.");
    }

    private static float SpatialPower(float[,,] values)
    {
        float total = 0f;
        for (int t = 0; t < Slices; t++)
        {
            Vector2 xWave = Vector2.Zero, yWave = Vector2.Zero;
            for (int y = 0; y < TileSide; y++)
            for (int x = 0; x < TileSide; x++)
            {
                xWave += BasisAt(x, TileSide) * values[t, y, x];
                yWave += BasisAt(y, TileSide) * values[t, y, x];
            }
            total += xWave.LengthSquared() + yWave.LengthSquared();
        }
        return total / (Slices * 2 * TileSide * TileSide * 0.25f);
    }

    private static float TemporalPower(float[,,] values)
    {
        float total = 0f;
        for (int y = 0; y < TileSide; y++)
        for (int x = 0; x < TileSide; x++)
        {
            Vector2 wave = Vector2.Zero;
            for (int t = 0; t < Slices; t++) wave += BasisAt(t, Slices) * values[t, y, x];
            total += wave.LengthSquared();
        }
        return total / (TileSide * TileSide * Slices * 0.25f);
    }

    private static Vector2 BasisAt(int step, int period) => Vector2.FromAngle(Mathf.Tau * step / period);

    private async Task VerifyVisibleModes()
    {
        Root.Size = new Vector2I(480, 271);
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        air.Environment.FogEnabled = false;
        var renderer = MaritimeLight.RendererFor(air.Environment)
            ?? throw new InvalidOperationException("The default sky did not bind its cloud compositor.");
        var camera = new Camera3D { Current = true };
        Root.AddChild(camera);
        var eye = new Vector3(0f, 45f, 0f);
        camera.LookAtFromPosition(eye, eye + new Vector3(0.2f, 0.85f, -1f), Vector3.Up);
        using var gradient = await Capture();
        renderer.JitterSampling = CloudRenderEffect.JitterMode.SpatiotemporalBlueNoise;
        using var blue = await Capture();
        using var held = await Capture();
        renderer.JitterSampling = CloudRenderEffect.JitterMode.InterleavedGradient;
        using var returned = await Capture();
        Check(!gradient.GetData().AsSpan().SequenceEqual(blue.GetData()), "The noise selector did not change cloud sampling.");
        Check(blue.GetData().AsSpan().SequenceEqual(held.GetData()), "Paused STBN clouds changed without scene motion.");
        Check(gradient.GetData().AsSpan().SequenceEqual(returned.GetData()), "Returning to legacy sampling left stale cloud history.");
        GD.Print("Cloud jitter modes switched and held deterministically in a 2× MSAA viewport.");
    }

    private async Task<Image> Capture()
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
