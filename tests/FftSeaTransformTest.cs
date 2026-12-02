using Godot;
using System;

public partial class FftSeaTransformTest : SceneTree
{
    public static readonly Vector2 Wind = new Vector2(0.101f, -0.073f);
    public const float Tolerance = 0.0001f;
    public const int BenchmarkFrames = 120;
    private const int PlanAllocationBudgetBytes = 4 * 1024;
    private int _failures;

    public override void _Initialize()
    {
        Callable.From(Run).CallDeferred();
    }

    private void Run()
    {
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--short-wind-timing") >= 0)
        {
            BenchmarkShortWind();
            Quit(_failures == 0 ? 0 : 1);
            return;
        }
        CheckDirectTransform(4);
        CheckDirectTransform(8);
        CheckTransformWorkspace();
        BenchmarkShortWind();
        CheckSpectralDisplacement();
        CheckSurfaceDerivatives();
        CheckStormSwellScale();
        CheckStormOrbitGain();
        foreach (var size in Enum.GetValues<SwellDomainSize>())
        {
            var sea = new FftSea { SwellDomain = size };
            Root.AddChild(sea);
            sea.Setup(Wind);
            Check(sea.ActiveDomainM == new Vector2((int)size, FftSea.DomainM.Y), "The configured swell domain was not published.");
            CheckPeriodAndTime(sea);
            Benchmark(sea);
            sea.Free();
        }
        GD.Print(string.Format("FFT sea checks finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private void CheckDirectTransform(int side)
    {
        var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)9917;
        var input = new Vector4[side * side];
        for (int index = 0; index < side * side; index++)
        {
            input[index] = new Vector4(rng.Randfn(), rng.Randfn(), rng.Randfn(), rng.Randfn());
        }
        var result = new FftSeaTransform(side).InversePair(input);
        for (int row = 0; row < side; row++)
        {
            for (int column = 0; column < side; column++)
            {
                var expected = DirectDft(input, side, new Vector2I(column, row));
                Check(result[row * side + column].DistanceTo(expected) < Tolerance, "Radix-2 inverse differs from direct 2D DFT.");
            }
        }
    }

    private Vector4 DirectDft(Vector4[] input, int side, Vector2I point)
    {
        var sum = Vector4.Zero;
        for (int row = 0; row < side; row++)
        {
            for (int column = 0; column < side; column++)
            {
                var angle = Mathf.Tau * (point.X * column + point.Y * row) / side;
                var mode = input[row * side + column];
                sum += mode * Mathf.Cos(angle) + new Vector4(-mode.Y, mode.X, -mode.W, mode.Z) * Mathf.Sin(angle);
            }
        }
        return sum / (float)(side * side);
    }

    private void CheckTransformWorkspace()
    {
        const int side = FftSea.Side;
        long start = GC.GetAllocatedBytesForCurrentThread();
        var plan = new FftSeaTransform(side);
        long planBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(planBytes <= PlanAllocationBudgetBytes, "The 64-cell FFT plan exceeded its compact twiddle and permutation storage.");
        var frequencies = new Vector4[side * side];
        var spatial = new Vector4[frequencies.Length];
        frequencies[1] = new Vector4(0.25f, 0.5f, -0.75f, 1);
        plan.InversePair(frequencies, spatial);
        ulong timer = Time.GetTicksUsec();
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < BenchmarkFrames; frame++)
            plan.InversePair(frequencies, spatial);
        long workingBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        double micros = (Time.GetTicksUsec() - timer) / (double)BenchmarkFrames;
        Check(workingBytes == 0, "Reusing FFT buffers allocated managed memory during a transform.");
        GD.Print($"64² FFT plan {planBytes} B, reused transform {micros:F1} µs, {workingBytes} B across {BenchmarkFrames} calls.");
    }

    private void CheckSpectralDisplacement()
    {
        var spectrum = new FftSeaSpectrum(new FftSeaTransform(FftSea.Side), FftSea.DomainM.X, FftSea.PeakLengthM.X, Wind.Normalized(), FftSea.LongSeed);
        foreach (float seconds in new Godot.Collections.Array<float> { 0.0f, 3.37f, 280.125f })
        {
            var result = spectrum.Snapshot(seconds);
            foreach (Vector2I grid in new Godot.Collections.Array<Vector2I> { new Vector2I(0, 0), new Vector2I(3, 19), new Vector2I(35, 41), new Vector2I(63, 63) })
            {
                var expected = DirectTravellingModes(spectrum, grid, seconds);
                var value = result[grid.Y * FftSea.Side + grid.X];
                Check(expected.DistanceTo(new Vector3(value.X, value.Y, value.Z)) < Tolerance, "Packed displacement differs from travelling Fourier modes.");
            }
        }
    }

    private Vector3 DirectTravellingModes(FftSeaSpectrum spectrum, Vector2I grid, float seconds)
    {
        var sum = Vector3.Zero;
        for (int mode = 0; mode < spectrum.PositiveModes.Count; mode++)
        {
            var index = spectrum.PositiveModes[mode];
            var cell = new Vector2I(index % FftSea.Side, Mathf.FloorToInt((float)index / FftSea.Side));
            var spatial = Mathf.Tau * (grid.X * cell.X + grid.Y * cell.Y) / (float)FftSea.Side;
            var travel = spectrum.PropagationModes[mode];
            var amplitudes = spectrum.SeedsModes[mode];
            var forward = new Vector2(amplitudes.X, amplitudes.Y).Rotated(spatial - travel.Z * seconds);
            var reverse = new Vector2(amplitudes.Z, amplitudes.W).Rotated(-spatial - travel.Z * seconds);
            var orbit = reverse.Y - forward.Y;
            sum += new Vector3(travel.X * orbit, forward.X + reverse.X, travel.Y * orbit);
        }
        return sum * (2.0f / (float)(FftSea.Side * FftSea.Side));
    }

    private void CheckStormSwellScale()
    {
        var spectrum = new FftSeaSpectrum(new FftSeaTransform(FftSea.Side), FftSea.DomainM.X, FftSea.PeakLengthM.X,
            Wind.Normalized(), FftSea.LongSeed, FftSea.StormSwellPeakM);
        var fair = Vector2.Zero;
        var squall = Vector2.Zero;
        for (int tick = 0; tick < 16; tick++)
        {
            fair += HeightAndSlopePower(spectrum.Snapshot(2.71f * tick));
            squall += HeightAndSlopePower(spectrum.Snapshot(2.71f * tick, 1.0f));
        }
        float fairLength = Mathf.Tau * Mathf.Sqrt(fair.X / fair.Y);
        float squallLength = Mathf.Tau * Mathf.Sqrt(squall.X / squall.Y);
        GD.Print($"Long-band RMS wavelengths, fair / squall: {fairLength:F1} / {squallLength:F1} m.");
        Check(squallLength > 1.20f * fairLength, "The storm swell must broaden even at equal input amplitude.");
    }

    private static Vector2 HeightAndSlopePower(Vector4[] samples)
    {
        var power = Vector2.Zero;
        int layer = FftSeaSpectrum.LayerSamples;
        for (int i = 0; i < FftSea.Side * FftSea.Side; i++)
        {
            float h = samples[i].Y;
            var slope = new Vector2(samples[layer + i].Y, samples[2 * layer + i].Y);
            power += new Vector2(h * h, slope.LengthSquared());
        }
        return power;
    }

    private void CheckStormOrbitGain()
    {
        var plan = new FftSeaTransform(FftSea.Side);
        var swell = new FftSeaSpectrum(plan, FftSea.DomainM.X, FftSea.PeakLengthM.X, Wind.Normalized(),
            FftSea.LongSeed, FftSea.StormSwellPeakM);
        var chop = new FftSeaSpectrum(plan, FftSea.DomainM.Y, FftSea.PeakLengthM.Y, Wind.Normalized(),
            FftSea.ShortSeed, band: FftSeaSpectrum.Band.LocalWindSea);
        const float sampleTime = 3.37f;
        float fair = OrbitToHeightRms(swell.Snapshot(sampleTime));
        float storm = OrbitToHeightRms(swell.Snapshot(sampleTime, 1));
        float wind = OrbitToHeightRms(chop.Snapshot(sampleTime, 1));
        GD.Print($"Orbital RMS / height RMS, fair, storm swell, storm wind sea: {fair:F3}, {storm:F3}, {wind:F3}.");
        Check(Mathf.Abs(fair - 1) < Tolerance && storm > wind && wind > fair,
            "The storm must compress the long crest most strongly while preserving fair orbits.");
    }

    private static float OrbitToHeightRms(Vector4[] samples)
    {
        float horizontal = 0, vertical = 0;
        for (int cell = 0; cell < FftSea.Side * FftSea.Side; cell++)
        {
            var wave = samples[cell];
            horizontal += wave.X * wave.X + wave.Z * wave.Z;
            vertical += wave.Y * wave.Y;
        }
        return Mathf.Sqrt(horizontal / vertical);
    }

    private void CheckPeriodAndTime(FftSea sea)
    {
        var p = new Vector2(-73.5f, 2.25f);
        float period = JointPeriodM(JointPeriodM((int)sea.ActiveDomainM.X, (int)sea.ActiveDomainM.Y),
            JointPeriodM((int)FftSea.DetailDomainM.X, (int)FftSea.DetailDomainM.Y));
        var longPeriod = new Vector2(period, -period);
        var step = 1.0f / FftSea.SnapshotHz;
        sea.UpdateField(step, Vector2.Right, FftSea.NominalStormScale);
        var start = sea.SampleDisplacement(p, 1.1f);
        sea.UpdateField(2.0f * step, Vector2.Right, FftSea.NominalStormScale);
        var end = sea.SampleDisplacement(p, 1.1f);
        sea.UpdateField(1.5f * step, Vector2.Right, FftSea.NominalStormScale);
        var midpoint = sea.SampleDisplacement(p, 1.1f);
        Check(midpoint.DistanceTo(start.Lerp(end, 0.5f)) < Tolerance, "Frame interpolation must use the two bracketing FFT snapshots.");
        Check(midpoint.DistanceTo(sea.SampleDisplacement(p + longPeriod, 1.1f)) < Tolerance,
            $"Negative world coordinates must wrap after {period} m for domains {sea.ActiveDomainM}.");
        sea.UpdateField(10488.93f, Vector2.Zero, 1.0f);
        sea.UpdateField(1.5f * step, Vector2.Right, FftSea.NominalStormScale);
        Check(midpoint.IsEqualApprox(sea.SampleDisplacement(p, 1.1f)), "Seeking to the same clock and weather must recover the same sea.");
    }

    private static int JointPeriodM(int first, int second)
    {
        int a = first, b = second;
        while (b != 0) (a, b) = (b, a % b);
        return first / a * second;
    }

    private void CheckSurfaceDerivatives()
    {
        var plan = new FftSeaTransform(FftSea.Side);
        float domain = FftSea.DomainM.X;
        var swell = new FftSeaSpectrum(plan, domain, FftSea.PeakLengthM.X, Wind.Normalized(), FftSea.LongSeed);
        var data = swell.Snapshot(3.37f);
        var weights = DerivativeDftWeights(domain);
        for (int z = 0; z < FftSea.Side; z++)
        for (int x = 0; x < FftSea.Side; x++)
            CheckSurfaceCell(data, weights, x, z);
        CheckCrestCurvature(data, domain);
        var former = (Vector4[])data.Clone();
        ShortWindDerivativeReference.WriteCentralDifferences(former, domain);
        float baseline = Mathf.Sqrt(HeightAndSlopePower(former).Y) / FftSea.Side;
        float spectral = Mathf.Sqrt(HeightAndSlopePower(data).Y) / FftSea.Side;
        GD.Print($"LONG_SWELL_GRID cells={FftSea.Side * FftSea.Side} slope_rms_central={baseline:F6} spectral={spectral:F6}");
        CheckShortWindDerivatives();
    }

    private void CheckSurfaceCell(ReadOnlySpan<Vector4> data, double[] weights, int x, int z)
    {
        int side = FftSea.Side;
        int layer = FftSeaSpectrum.LayerSamples;
        int index = z * side + x;
        var dx = Vector4.Zero;
        var dz = Vector4.Zero;
        for (int offset = 0; offset < side; offset++)
        {
            dx += data[z * side + (x + offset) % side] * (float)weights[offset];
            dz += data[((z + offset) % side) * side + x] * (float)weights[offset];
        }
        dx.W = dz.Y;
        dz.W = 0f;
        Check(data[layer + index].DistanceTo(dx) < Tolerance && data[2 * layer + index].DistanceTo(dz) < Tolerance,
            "An atlas derivative differs from the direct DFT of its displacement.");
        if (z == 0)
            for (int field = 0; field < FftSeaSpectrum.LayersPerTile; field++)
                Check(data[field * layer + index] == data[field * layer + index + side * side], "Filtering must wrap within its own layer.");
    }

    private void CheckCrestCurvature(Vector4[] data, float domain)
    {
        const int Side = FftSea.Side;
        float cell = domain / Side;
        float low = 0f, high = 0f;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            float Height(int east, int south) => data[Mathf.PosMod(z + south, Side) * Side + Mathf.PosMod(x + east, Side)].Y;
            float expected = (4f * Height(0, 0) - Height(-1, 0) - Height(1, 0) - Height(0, -1) - Height(0, 1)) / (cell * cell);
            float curvature = data[z * Side + x].W;
            Check(Mathf.Abs(curvature - expected) < Tolerance, "The signed crest curvature did not match the periodic height stencil.");
            low = Mathf.Min(low, curvature);
            high = Mathf.Max(high, curvature);
        }
        Check(low < -Tolerance && high > Tolerance, "The atlas must distinguish concave troughs from convex crests.");
    }

    private void Benchmark(FftSea sea)
    {
        var elapsed = Time.GetTicksUsec();
        for (int frame = 0; frame < BenchmarkFrames; frame++)
        {
            sea.UpdateField((float)frame / FftSea.SnapshotHz, Vector2.Right, FftSea.NominalStormScale);
        }
        var averageMs = (Time.GetTicksUsec() - elapsed) / (1000.0f * BenchmarkFrames);
        GD.Print($"Saturated {sea.ActiveDomainM}/{FftSea.DetailDomainM} m four-cascade FFT and atlas publication: {averageMs:F2} ms per snapshot.");
    }

    private void Check(bool valid, string message)
    {
        if (!valid)
        {
            _failures += 1;
            GD.PushError(message);
        }
    }
}
