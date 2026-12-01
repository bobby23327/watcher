using Godot;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

public partial class CloudBlueNoiseTest : AsyncSceneTest
{
    private const int TileSide = 32;
    private const int Slices = 32;
    private const int SliceColumns = 8;
    private const int RankLevels = 256;
    private const int SettleFrames = 8;
    private const float ReplayCloudClock = 9f;
    private const float MaximumLowFrequencyPower = 0.55f;
    private const float MaximumJitterBiasRms = 0.01f;

    protected override async Task RunTest()
    {
        var values = ReadAtlas();
        float spatial = SpatialPower(values);
        GD.Print($"Cloud blue noise normalized spatial power: {spatial:F3}.");
        Check(spatial < MaximumLowFrequencyPower, "The cloud noise tile must suppress low spatial frequencies.");
        VerifyPhaseSampling(values, SharedCursorVisits());
        var independent = typeof(CloudBlueNoise).GetNestedType("PhaseSlices", BindingFlags.NonPublic);
        if (independent != null) VerifyPhaseSampling(values, IndependentCursorVisits(independent));
        if (RenderingServer.GetRenderingDevice() != null) await VerifyVisibleModes();
        Quit();
    }

    private static int[,] SharedCursorVisits()
    {
        const int phases = CloudBlueNoise.CheckerboardPhases;
        var visits = new int[phases, Slices];
        var cursor = new CloudBlueNoise.Cursor(0, 0f);
        for (int frame = 0; frame < Slices * phases; frame++)
        {
            Check(cursor.Slice >= 0 && cursor.Slice < Slices, $"Invalid blue-noise slice {cursor.Slice}.");
            Check(cursor.Advance(frame) == cursor, "A frozen cloud clock must retain the same blue-noise slice.");
            visits[frame % phases, frame / phases] = cursor.Slice;
            cursor = cursor.Advance(frame + 1);
        }
        Check(cursor.Slice == visits[0, 0], "Cloud blue noise must wrap after a complete atlas cycle.");
        return visits;
    }

    private static int[,] IndependentCursorVisits(Type sampler)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var create = sampler.GetConstructor(instance, null, [typeof(float)], null)
            ?? throw new MissingMethodException(sampler.Name, ".ctor(float)");
        var update = sampler.GetMethod("Advance", instance) ?? throw new MissingMethodException(sampler.Name, "Advance");
        var slices = sampler.GetProperty("SliceIndices", instance) ?? throw new MissingMemberException(sampler.Name, "SliceIndices");
        object state = create.Invoke([0f]);
        return SampleIndependentPhases((phase, clock) =>
        {
            state = update.Invoke(state, [phase, clock]);
            return (Vector4)slices.GetValue(state);
        });
    }

    private static int[,] SampleIndependentPhases(Func<int, float, Vector4> advance)
    {
        const int phases = CloudBlueNoise.CheckerboardPhases;
        var visits = new int[phases, Slices];
        Vector4 previous = Vector4.Zero;
        // A weather tick shared by all four draws must advance each phase exactly once.
        for (int tick = 0; tick < Slices; tick++)
        for (int phase = 0; phase < phases; phase++)
        {
            var current = advance(phase, tick);
            visits[phase, tick] = Mathf.RoundToInt(current[phase]);
            Check(current[phase] == visits[phase, tick] && visits[phase, tick] is >= 0 and < Slices,
                $"Invalid phase {phase} blue-noise slice {current[phase]}.");
            for (int other = 0; other < phases; other++)
                Check(other == phase || current[other] == previous[other], $"Phase {phase} advanced phase {other}'s blue noise.");
            Check(advance(phase, tick) == current, $"A frozen cloud clock changed phase {phase}'s blue noise.");
            previous = current;
        }
        for (int phase = 0; phase < phases; phase++)
            Check(advance(phase, Slices)[phase] == visits[phase, 0], $"Phase {phase} did not wrap to its initial slice.");
        GD.Print("Cloud blue noise checked production phase cursors with a weather tick shared by all four draws.");
        return visits;
    }

    private static float[,,] ReadAtlas()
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
            values[t, y, x] = (rank + 0.5f) / RankLevels - 0.5f;
        }
        foreach (int occurrences in histogram)
            Check(occurrences == values.Length / RankLevels, "Cloud blue noise rank coverage changed on import.");
        return values;
    }

    private static void VerifyPhaseSampling(float[,,] values, int[,] visits)
    {
        for (int phase = 0; phase < visits.GetLength(0); phase++)
        {
            var slices = new HashSet<int>();
            for (int visit = 0; visit < Slices; visit++) slices.Add(visits[phase, visit]);
            Check(slices.Count == Slices, $"Checkerboard phase {phase} visited {slices.Count} of {Slices} blue-noise slices.");
            var (power, bias) = TemporalPowerAndBias(values, visits, phase);
            GD.Print($"Cloud blue noise phase {phase}: {slices.Count} slices, normalized first/fourth harmonics " +
                $"{power.X:F3}/{power.Y:F3}, RMS jitter bias {bias:F5} of a step.");
            Check(Mathf.Max(power.X, power.Y) < MaximumLowFrequencyPower && bias < MaximumJitterBiasRms,
                $"Checkerboard phase {phase} has excessive temporal power or systematic sampling bias.");
        }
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
                float amplitude = BinaryAmplitude(values[t, y, x]);
                xWave += BasisAt(x, TileSide) * amplitude;
                yWave += BasisAt(y, TileSide) * amplitude;
            }
            total += xWave.LengthSquared() + yWave.LengthSquared();
        }
        return total / (Slices * 2 * TileSide * TileSide * 0.25f);
    }

    private static (Vector2 Power, float BiasRms) TemporalPowerAndBias(float[,,] values, int[,] visits, int phase)
    {
        Vector2 power = Vector2.Zero;
        float biasSquares = 0f;
        for (int y = 0; y < TileSide; y++)
        for (int x = 0; x < TileSide; x++)
        {
            Vector2 fundamental = Vector2.Zero, fourth = Vector2.Zero;
            float bias = 0f;
            for (int visit = 0; visit < Slices; visit++)
            {
                float jitter = values[visits[phase, visit], y, x];
                float amplitude = BinaryAmplitude(jitter);
                fundamental += BasisAt(visit, Slices) * amplitude;
                fourth += BasisAt(CloudBlueNoise.CheckerboardPhases * visit, Slices) * amplitude;
                bias += jitter;
            }
            power += new Vector2(fundamental.LengthSquared(), fourth.LengthSquared());
            biasSquares += Mathf.Pow(bias / Slices, 2f);
        }
        const int pixels = TileSide * TileSide;
        return (power / (pixels * Slices * 0.25f), Mathf.Sqrt(biasSquares / pixels));
    }

    private static float BinaryAmplitude(float jitter) => jitter < 0f ? -0.5f : 0.5f;

    private static Vector2 BasisAt(int step, int period) => Vector2.FromAngle(Mathf.Tau * step / period);

    private async Task VerifyVisibleModes()
    {
        Root.Size = new Vector2I(480, 271);
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        air.Environment.FogEnabled = false;
        air.Clouds.SetShaderParameter("cloud_clock", ReplayCloudClock);
        var renderer = MaritimeLight.RendererFor(air.Environment)
            ?? throw new InvalidOperationException("The default sky did not bind its cloud compositor.");
        var camera = new Camera3D { Current = true };
        Root.AddChild(camera);
        var eye = new Vector3(0f, 45f, 0f);
        camera.LookAtFromPosition(eye, eye + new Vector3(0.2f, 0.85f, -1f), Vector3.Up);
        renderer.JitterSampling = CloudRenderEffect.JitterMode.InterleavedGradient;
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
