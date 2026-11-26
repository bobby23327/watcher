using Godot;
using System;
using System.Threading.Tasks;

public partial class RippleGridRegression : AsyncSceneTest
{
    private const int Size = WadingRippleGpu.Resolution, TravelTicks = 24;
    private const float Cell = PlayerWadingRipples.CellMeters;
    private static readonly Vector2I Origin = -Vector2I.One * (Size / 2);
    private static readonly Vector2 Center = -Vector2.One * (Cell / 2);

    protected override async Task RunTest()
    {
        using (var gpu = new WadingRippleGpu())
        {
            await CheckWindow(gpu);
            await CheckTransport(gpu);
            await CheckDryShore(gpu);
            await CheckPressure(gpu);
            await CheckFftPhases(gpu);
        }
        await Draw();
        GD.Print("Wading grid passed: signed seam, overlap, teleport, currents, depth, dry shore and FFT phase coupling.");
        Quit();
    }

    private static WadingBackground Uniform(Vector2I origin, float depth, float current = 0) =>
        new(origin, _ => new(0, -depth, new(current, 0)));

    private async Task CheckWindow(WadingRippleGpu gpu)
    {
        var water = Uniform(Origin, 0.16f);
        using var driven = await Read(gpu.Advance(water, Center, Vector2.Right, 1));
        float bow = driven.GetPixel(0, Size - 1).R, wake = driven.GetPixel(Size - 2, Size - 1).R;
        if (bow <= 0 || wake >= 0 || !Mathf.IsEqualApprox(bow, -wake))
            throw new InvalidOperationException("The signed dipole must straddle the torus seam.");
        var moved = Uniform(Origin + Vector2I.Right, 0.16f);
        using var propagated = await Read(gpu.Advance(moved, Center, Vector2.Zero, 1));
        int beyondDrive = Mathf.CeilToInt(0.29f / Cell) - 1;
        if (driven.GetPixel(beyondDrive, Size - 1).R != 0 || propagated.GetPixel(beyondDrive, Size - 1).R <= 0)
            throw new InvalidOperationException("The ripple did not propagate after moving one cell.");
        gpu.Advance(Uniform(moved.Origin + Vector2I.Right * Size, 1), Center, Vector2.Zero, 1);
        using var reset = await Read(gpu.Advance(water, Center, Vector2.Zero, 2));
        CheckEmpty(reset);
    }

    private async Task CheckTransport(WadingRippleGpu gpu)
    {
        using var left = await Wake(gpu, Uniform(Origin, 0.36f, -0.9f), Center);
        using var right = await Wake(gpu, Uniform(Origin, 0.36f, 0.9f), Center);
        using var shallow = await Wake(gpu, Uniform(Origin, 0.16f), Center);
        using var deep = await Wake(gpu, Uniform(Origin, 0.81f), Center);
        var l = Moments(left);
        var r = Moments(right);
        float travel = TravelTicks * WadingBackground.TickSeconds * 0.9f;
        if (l.X >= -travel * 0.6f || r.X <= travel * 0.6f || Mathf.Abs(l.X + r.X) > Cell)
            throw new InvalidOperationException($"Opposing currents did not advect the same dipole: {l.X}, {r.X} m.");
        float shallowRadius = Moments(shallow).Y, deepRadius = Moments(deep).Y;
        if (deepRadius <= shallowRadius * 1.5f)
            throw new InvalidOperationException($"The deeper column failed to carry waves faster: {shallowRadius}, {deepRadius} m.");
        GD.Print($"Wading transport: centres {l.X:F3}/{r.X:F3} m; still-water RMS radii {shallowRadius:F3}/{deepRadius:F3} m.");
    }

    private async Task<Image> Wake(WadingRippleGpu gpu, WadingBackground water, Vector2 source, int travelTicks = TravelTicks)
    {
        gpu.ResetHistory();
        gpu.Advance(water, source, Vector2.Right, 1);
        Texture2Drd state = null;
        for (int tick = 0; tick < travelTicks; tick += 2)
            state = gpu.Advance(water, source, Vector2.Zero, 2);
        return await Read(state);
    }

    private static Vector2 Moments(Image field)
    {
        double mass = 0, weightedX = 0, radiusSquared = 0;
        for (int z = -Size / 2; z < Size / 2; z++)
        for (int x = -Size / 2; x < Size / 2; x++)
        {
            var p = (new Vector2(x, z) + Vector2.One * 0.5f) * Cell - Center;
            float weight = Mathf.Abs(field.GetPixel(x & (Size - 1), z & (Size - 1)).R);
            mass += weight;
            weightedX += weight * p.X;
            radiusSquared += weight * p.LengthSquared();
        }
        if (!(mass > 0 && double.IsFinite(mass))) throw new InvalidOperationException("Expected a finite, nonempty wake.");
        return new((float)(weightedX / mass), (float)Math.Sqrt(radiusSquared / mass));
    }

    private async Task CheckDryShore(WadingRippleGpu gpu)
    {
        var shore = new WadingBackground(Origin, p => new(0, p.X, Vector2.Right));
        using var state = await Wake(gpu, shore, Center);
        _ = Moments(state);
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size / 2; x++)
            if (state.GetPixel(x, z) != new Color(0, 0, 0, 0))
                throw new InvalidOperationException("Dry land retained perturbation height or discharge.");
    }

    private async Task CheckPressure(WadingRippleGpu gpu)
    {
        var shore = new WadingBackground(Origin, point => new(0, point.X, Vector2.Zero));
        gpu.ResetHistory();
        using var still = await Read(gpu.Advance(shore, Center, Vector2.Zero, 1));
        CheckEmpty(still);
        using var struck = await Read(gpu.Advance(shore, Center, Vector2.Zero, 1, 1));
        float trough = 0, crest = 0;
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            float height = struck.GetPixel(x, z).R;
            if (x < Size / 2 && height != 0) throw new InvalidOperationException("Thunder shook dry land.");
            trough = Mathf.Min(trough, height);
            crest = Mathf.Max(crest, height);
        }
        if (trough >= 0 || crest <= 0) throw new InvalidOperationException("Missing thunder-induced capillary waves.");
    }

    private async Task CheckFftPhases(WadingRippleGpu gpu)
    {
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        sea.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(sea);
        try
        {
            await ComparePhasesAt(gpu, sea, new(-10, 41), 8);
            await ComparePhasesAt(gpu, sea, new(-10, 70), TravelTicks);
        }
        finally { sea.Free(); }
    }

    private async Task ComparePhasesAt(WadingRippleGpu gpu, Ocean sea, Vector2 source, int ticks)
    {
        var fft = sea.GetNode<FftSea>("FFTSea");
        var origin = (Vector2I)(source / Cell).Floor() + Origin;
        fft.UpdateField(0, Vector2.Zero, 1);
        var first = new WadingBackground(origin, sea.SampleWadingColumn);
        fft.UpdateField(3.5f, Vector2.Zero, 1);
        var second = new WadingBackground(origin, sea.SampleWadingColumn);
        gpu.ResetHistory();
        gpu.Advance(first, source, Vector2.Zero, 2);
        using var idle = await Read(gpu.Advance(second, source, Vector2.Zero, 2));
        CheckEmpty(idle);
        using var a = await Wake(gpu, first, source, ticks);
        using var b = await Wake(gpu, second, source, ticks);
        AssertDifferentWakes(a, b);
    }

    private static void AssertDifferentWakes(Image a, Image b)
    {
        double difference = 0, totalA = 0, totalB = 0;
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            float first = a.GetPixel(x, z).R, second = b.GetPixel(x, z).R;
            difference += Mathf.Abs(first - second);
            totalA += Mathf.Abs(first);
            totalB += Mathf.Abs(second);
        }
        double relative = difference / Math.Max(totalA, totalB);
        if (!(Math.Min(totalA, totalB) > 0 && double.IsFinite(relative) && relative > 0.02))
            throw new InvalidOperationException($"FFT phase did not change the finite driven wake: magnitudes {totalA}/{totalB}, difference {relative}.");
        GD.Print($"Wading FFT phase: relative height-field difference {relative:F3}; unforced field exactly zero.");
    }

    private SignalAwaiter Draw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task<Image> Read(Texture2Drd texture)
    {
        await Draw();
        var image = texture.GetImage() ?? throw new InvalidOperationException("Cannot read back the ripple state.");
        if (image.GetSize() != Vector2I.One * Size || image.GetFormat() != Image.Format.Rgbah)
            throw new InvalidOperationException("Expected a 256-square RGBA16F perturbation state.");
        return image;
    }

    private static void CheckEmpty(Image image)
    {
        var data = image.GetData();
        for (int i = 0; i < data.Length; i += sizeof(ushort))
            if (BitConverter.ToHalf(data, i) != (Half)0)
                throw new InvalidOperationException("Unexpected height or discharge in an unforced field.");
    }
}
