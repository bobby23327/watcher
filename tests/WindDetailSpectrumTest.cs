using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Complex = System.Numerics.Complex;

public partial class WindDetailSpectrumTest : AsyncSceneTest
{
    private const int Side = FftSeaSpectrum.Resolution;
    private const int Layer = FftSeaSpectrum.LayerSamples;
    private const int Seed = 18371;
    private static readonly Vector2 Wind = new Vector2(0.9f, -0.2f).Normalized();
    private readonly FftSeaTransform _plan = new(Side);

    protected override Task RunTest()
    {
        CheckBand(FftSeaSpectrum.Band.WindChop, 24f, 4f, DetailSeaBandSettings.Chop);
        CheckBand(FftSeaSpectrum.Band.WindRipple, 8f, 1.4f, DetailSeaBandSettings.Ripple);
        CheckGroups();
        CheckLongLoop();
        CheckEmptyBand();
        CheckShortFetchPublication();
        Quit();
        return Task.CompletedTask;
    }

    private FftSeaSpectrum Spectrum(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings settings,
        float period = 0f) => new(_plan, domain, peak, Wind, Seed, band: band, detailSettings: settings, repeatSeconds: period);

    private void CheckBand(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings settings)
    {
        var spectrum = Spectrum(band, domain, peak, settings);
        var map = spectrum.Snapshot(3.75f, 0.4f);
        CheckWrapAndDerivatives(map, domain);
        CheckTwoPhaseWarps(band, domain, peak, settings);
        CheckForcing(spectrum, domain, band);
        CheckDepth(band, domain, peak, settings);
        CheckShortFetch(band, domain, peak, settings);
        var periodic = Spectrum(band, domain, peak, settings, 17f);
        Require(periodic.Snapshot(1.25f, 0.4f).AsSpan().SequenceEqual(periodic.Snapshot(18.25f, 0.4f)),
            $"{band} failed its configured phase loop.");
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        spectrum.WriteSnapshot(3.75f, 1f, new Vector4[spectrum.ModeCount], buffer);
        foreach (var sample in buffer.Samples.Span) Require(sample == Vector4.Zero, "A silent spectrum acquired roughness.");
        Measure(spectrum, band);
    }

    private static void CheckWrapAndDerivatives(ReadOnlySpan<Vector4> samples, float domain)
    {
        CheckStationaryBins(samples);
        var kernel = new float[Side];
        for (int offset = 0; offset < Side; offset++)
        for (int mode = 1; mode < Side / 2; mode++)
            kernel[offset] += (float)(2.0 / Side * Math.Tau * mode / domain * Math.Sin(Math.Tau * mode * offset / Side));
        for (int layer = 0; layer < FftSeaSpectrum.LayersPerTile; layer++)
            Require(samples.Slice(layer * Layer, Side).SequenceEqual(samples.Slice(layer * Layer + Side * Side, Side)),
                "The detail atlas border did not wrap.");
        foreach (var point in new[] { Vector2I.Zero, new Vector2I(63, 35), new Vector2I(7, 63), new Vector2I(21, 13) })
        {
            var dx = Vector4.Zero;
            var dz = Vector4.Zero;
            for (int d = 0; d < Side; d++)
            {
                dx += samples[point.Y * Side + (point.X + d) % Side] * kernel[d];
                dz += samples[((point.Y + d) % Side) * Side + point.X] * kernel[d];
            }
            dx.W = dz.Y;
            int i = point.Y * Side + point.X;
            Require(dx.DistanceTo(samples[Layer + i]) < 0.0006f && dz.DistanceTo(samples[2 * Layer + i]) < 0.0006f,
                "A spatially modulated height or orbit differs from its independent Fourier derivative.");
        }
    }

    private static void CheckStationaryBins(ReadOnlySpan<Vector4> samples)
    {
        var dc = Vector4.Zero;
        for (int row = 0; row < Side; row++)
        {
            var nyquistX = Vector4.Zero;
            var nyquistZ = Vector4.Zero;
            for (int column = 0; column < Side; column++)
            {
                float sign = (column & 1) == 0 ? 1f : -1f;
                dc += samples[row * Side + column];
                nyquistX += sign * samples[row * Side + column];
                nyquistZ += sign * samples[column * Side + row];
            }
            Require(MathF.Max(nyquistX.Length(), nyquistZ.Length()) / Side < 0.00001f, "A Nyquist line leaked into the wave tile.");
        }
        Require(dc.Length() / (Side * Side) < 0.00001f, "The packet model changed the mean water level.");
    }

    private static void CheckForcing(FftSeaSpectrum spectrum, float domain, FftSeaSpectrum.Band band)
    {
        var seeds = new Vector4[spectrum.ModeCount];
        var weights = new FftSeaSpectrum.DirectionalWeights(spectrum);
        weights.Retarget(Wind, 4f);
        weights.WriteSnapshotSeeds(0.5f, seeds);
        var fair = Moments(spectrum, domain, seeds, Wind);
        weights.Retarget(Wind, 14f);
        weights.WriteSnapshotSeeds(0.5f, seeds);
        var strong = Moments(spectrum, domain, seeds, Wind);
        var history = new WindSeaHistory(spectrum, Wind, domain / 6f);
        history.Advance(-Wind, 0.5f, 1800f, seeds, 14f);
        var reverse = Moments(spectrum, domain, seeds, Wind);
        Require(strong.X < fair.X * 0.95f && strong.Y > 0.40f && reverse.Y < -0.40f,
            $"The wind/fetch targets failed to change propagation: {fair}, {strong}, {reverse}.");
        GD.Print($"{band} k centroid (4→14 m/s) {fair.X:F3} → {strong.X:F3} rad/m, directional moment {strong.Y:F3} → {reverse.Y:F3} after reversal.");
    }

    private static Vector2 Moments(FftSeaSpectrum spectrum, float domain, Vector4[] seeds, Vector2 heading)
    {
        var moments = Vector2.Zero;
        float power = 0;
        for (int i = 0; i < seeds.Length; i++)
        {
            int index = spectrum.PositiveModes[i], x = index % Side;
            var k = new Vector2(x > Side / 2 ? x - Side : x, index / Side) * (Mathf.Tau / domain);
            var a = seeds[i];
            float plus = a.X * a.X + a.Y * a.Y, minus = a.Z * a.Z + a.W * a.W;
            moments += new Vector2(k.Length() * (plus + minus), k.Normalized().Dot(heading) * (plus - minus));
            power += plus + minus;
        }
        return moments / power;
    }

    private void CheckDepth(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings settings)
    {
        float depth = peak * 0.12f;
        var shallow = Spectrum(band, domain, peak, settings with { DepthMeters = depth });
        var deep = Spectrum(band, domain, peak, settings);
        int mode = FindMode(shallow, new Vector2I(6, 0));
        int other = FindMode(deep, new Vector2I(6, 0));
        float k = Mathf.Tau * 6 / domain;
        float omega = shallow.PropagationModes[mode].Z;
        Require(MathF.Abs(omega * omega - FftSeaSpectrum.Gravity * k * MathF.Tanh(k * depth)) < 0.00005f &&
            omega < deep.PropagationModes[other].Z * 0.90f, "Finite-depth dispersion lost its depth response.");
        var shortFetch = Spectrum(band, domain, peak, settings with { FetchMeters = settings.FetchMeters * 0.35f });
        var a = Moments(deep, domain, System.Linq.Enumerable.ToArray(deep.SeedsModes), Wind);
        var b = Moments(shortFetch, domain, System.Linq.Enumerable.ToArray(shortFetch.SeedsModes), Wind);
        Require(b.X > a.X * 1.05f, $"A shorter wind fetch did not favour shorter waves: {a.X} → {b.X} rad/m.");
        var crossing = Spectrum(band, domain, peak, settings with { CrossingFraction = 1f, CrossingAngleDegrees = 90f });
        var crossed = Moments(crossing, domain, System.Linq.Enumerable.ToArray(crossing.SeedsModes), Wind.Rotated(Mathf.Pi / 2f));
        Require(crossed.Y > 0.55f && MathF.Abs(Moments(crossing, domain, System.Linq.Enumerable.ToArray(crossing.SeedsModes), Wind).Y) < 0.30f,
            $"The authored crossing source did not steer its own spectrum: {crossed}.");
        GD.Print($"{band} finite-depth omega at mode (6,0): {omega:F4}/{deep.PropagationModes[other].Z:F4} rad/s; fetch reduction k {a.X:F3} → {b.X:F3}.");
    }

    private static int FindMode(FftSeaSpectrum spectrum, Vector2I cell)
    {
        int address = cell.Y * Side + cell.X;
        for (int i = 0; i < spectrum.ModeCount; i++)
            if (spectrum.PositiveModes[i] == address) return i;
        throw new InvalidOperationException($"Missing spectral mode {cell}.");
    }

    private void CheckShortFetch(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings settings)
    {
        foreach (float crossingShare in new[] { 0f, settings.CrossingFraction, 1f })
        {
            var shortFetch = Spectrum(band, domain, peak, settings with { FetchMeters = 1f, CrossingFraction = crossingShare });
            var weights = new FftSeaSpectrum.DirectionalWeights(shortFetch);
            var seeds = new Vector4[shortFetch.ModeCount];
            foreach (float speed in new[] { AirConditions.FairSpeed, 1.21f, 0.5f })
            {
                weights.Retarget(-Wind, speed);
                weights.WriteSnapshotSeeds(0.45f, seeds);
                double variance = 0;
                foreach (var pair in seeds) variance += 2d * pair.LengthSquared() / (Side * Side * Side * Side);
                Require(Math.Abs(variance - 1d) < 0.00002d, $"{band} at one metre fetch lost normalized power: {variance}.");
                var moments = Moments(shortFetch, domain, seeds, -Wind);
                Require(moments.IsFinite() && moments.X > 0.85f * settings.ShortWaveCutoffRatio * Mathf.Tau / peak,
                    $"{band} at one metre fetch did not concentrate near its represented short-wave edge: {moments.X} rad/m.");
                var buffer = new FftSeaSpectrum.SnapshotBuffer();
                shortFetch.WriteSnapshot(2.375f, 0.45f, seeds, buffer);
                foreach (var value in buffer.Samples.Span) Require(value.IsFinite(), "A one-metre fetch produced a non-finite water surface.");
                Require(Rms(buffer.Samples.Span, 0, 1) > 0.01, "The band-limited fetch did not displace water.");
            }
        }
        GD.Print($"{band} at 1 m fetch retained unit seed variance at fair, onset and low wind, including isolated crossing lobes.");
    }

    private void CheckEmptyBand()
    {
        var settings = DetailSeaBandSettings.Chop with { ShortWaveCutoffRatio = 0.54f };
        try { settings.Validate(); throw new InvalidOperationException("A short-wave cutoff below the peak was accepted."); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == nameof(settings.ShortWaveCutoffRatio)) { }
        try
        {
            Spectrum(FftSeaSpectrum.Band.WindChop, 24f, 0.1f, settings with { ShortWaveCutoffRatio = 1.1f });
            throw new InvalidOperationException("A wave band completely above the grid's carrier limit was accepted.");
        }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "peakLength" && e.Message.Contains("Fourier cell")) { }
    }

    private void CheckShortFetchPublication()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        try
        {
            sea.ConfigureDetailSpectra(DetailSeaBandSettings.Chop with { FetchMeters = 1f },
                DetailSeaBandSettings.Ripple with { FetchMeters = 1f }, 0f);
            sea.SetBandContributions(new(0f, 0f, 1f, 1f));
            sea.Setup(Wind);
            sea.SetAirVelocity(-Wind * 1.21f);
            sea.AdvanceField(8.375f, 8.375f, Vector2.Zero, FftSea.NominalStormScale, 0.009f);
            var point = new Vector2(7.5f, -4.25f);
            var offset = sea.SampleDisplacement(point, 0);
            var velocity = sea.SampleOrbitalVelocity(point, 0);
            Require(offset.IsFinite() && velocity.IsFinite() && offset.Length() > 0.00001f && velocity.Length() > 0.00001f,
                "A published detail sea with one metre fetch lost its displacement or orbital velocity.");
            GD.Print($"1 m fetch at 1.21 m/s wind published a detail-only sample of {offset.Y:F5} m at {velocity.Y:F5} m/s.");
        }
        finally { sea.Free(); }
    }

    private void CheckGroups()
    {
        var shape = DetailSeaBandSettings.Chop;
        var plain = shape with { GroupContrast = 0f, PhaseWarpFraction = 0f, AdvectedNoiseFraction = 0f };
        var reference = SingleMode(plain);
        var envelope = SingleMode(plain with { GroupContrast = 0.5f });
        var warp = SingleMode(plain with { PhaseWarpFraction = 0.07f });
        var noise = SingleMode(plain with { AdvectedNoiseFraction = 0.20f });
        float modulation = HeightChange(reference, envelope);
        float curve = HeightChange(reference, warp);
        float roughness = HeightChange(reference, noise);
        Require(modulation > 0.15f && curve > 0.12f && roughness > 0.07f, "A small-wave component failed to displace water.");
        for (int i = 0; i < Side * Side; i++)
            Require(Math.Abs(reference[i].X - noise[i].X) + Math.Abs(reference[i].Z - noise[i].Z) < 0.00001f,
                "The independent advected height noise changed the horizontal orbit.");
        var nextReference = SingleMode(plain, 1f);
        var nextNoise = SingleMode(plain with { AdvectedNoiseFraction = 0.20f }, 1f);
        for (int i = 0; i < Side * Side; i++) nextNoise[i] -= nextReference[i] - reference[i];
        Require(HeightChange(noise, nextNoise) > 0.025f, "The advected directional small waves froze in chart space.");
        GD.Print($"Single 4 m wave RMS displacement change: envelope {modulation:F3}, spatial warp {curve:F3}, advected roughness {roughness:F3} m.");
    }

    private Vector4[] SingleMode(DetailSeaBandSettings settings, float time = 0.625f)
    {
        var spectrum = Spectrum(FftSeaSpectrum.Band.WindChop, 24f, 4f, settings);
        var seeds = new Vector4[spectrum.ModeCount];
        seeds[FindMode(spectrum, new Vector2I(6, 0))].X = 0.5f * Side * Side;
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        spectrum.WriteSnapshot(time, 0.5f, seeds, buffer);
        return buffer.Samples.ToArray();
    }

    private static float HeightChange(Vector4[] a, Vector4[] b)
    {
        double sum = 0;
        for (int i = 0; i < Side * Side; i++) sum += Math.Pow(a[i].Y - b[i].Y, 2);
        return (float)Math.Sqrt(sum / (Side * Side));
    }

    private readonly record struct WarpPeaks(Complex Carrier, Complex Long, Complex Short);

    private void CheckTwoPhaseWarps(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings settings)
    {
        var shape = settings with { GroupContrast = 0f, AdvectedNoiseFraction = 0f };
        var k = new Vector2I(6, 2);
        var sea = Spectrum(band, domain, peak, shape);
        var before = OneCarrier(Spectrum(band, domain, peak, shape with { PhaseWarpFraction = 0f }), k, 0.625f);
        var warped = OneCarrier(sea, k, 0.625f);
        var diagonal = new Vector2I(1, 1);
        var opposite = new Vector2I(-1, 1);
        var wide = HeightBin(warped, k + diagonal).Magnitude > HeightBin(warped, k + opposite).Magnitude ? diagonal : opposite;
        var fine = new Vector2I(-wide.X, 3);
        Require(HeightBin(before, k + wide).Magnitude + HeightBin(before, k + fine).Magnitude < 0.000001,
            "Zero phase warp must leave an isolated carrier.");
        var peaks = ReadWarpPeaks(warped, k, wide, fine);
        var next = ReadWarpPeaks(OneCarrier(sea, k, 1.625f), k, wide, fine);
        double largeRate = -(next.Long / peaks.Long).Phase, smallRate = -(next.Short / peaks.Short).Phase;
        Require(largeRate > 0 && smallRate > largeRate * 1.3 && smallRate / fine.Length() < largeRate / wide.Length(),
            "The short and long phase patterns must have distinct temporal frequencies and physical speeds.");
        CheckWarpModel(warped, peaks, k, wide, fine, domain, peak, shape);
        CheckWarpLoopAndEdge(band, domain, peak, shape, k, wide, fine);
        CheckWidePhaseIndex(band, domain, shape, wide, fine);
        GD.Print($"{band} single carrier {k}: warp periods {domain / wide.Length():F3}/{domain / fine.Length():F3} m, " +
            $"rates {largeRate:F5}/{smallRate:F5} rad/s, side/carrier {peaks.Long.Magnitude:F5}/{peaks.Short.Magnitude:F5}, " +
            $"mixed {HeightBin(warped, k + wide + fine).Magnitude / peaks.Carrier.Magnitude:F6}, height change {HeightChange(before, warped):F5} m RMS.");
    }

    private static Vector4[] OneCarrier(FftSeaSpectrum spectrum, Vector2I cell, float time)
    {
        var seeds = new Vector4[spectrum.ModeCount];
        seeds[FindMode(spectrum, cell)].X = 0.5f * Side * Side;
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        spectrum.WriteSnapshot(time, 0.5f, seeds, buffer);
        return buffer.Samples.ToArray();
    }

    private void CheckWidePhaseIndex(FftSeaSpectrum.Band band, float domain, DetailSeaBandSettings shape,
        Vector2I wide, Vector2I fine)
    {
        float peak = 0.98f * domain;
        var k = new Vector2I(28, 22);
        var broad = shape with { PhaseWarpFraction = 0.12f, ShortWaveCutoffRatio = 50f };
        var samples = OneCarrier(Spectrum(band, domain, peak, broad), k, 0f);
        var wave = (Vector2)k * (Mathf.Tau / domain);
        double large = wave.Dot(Wind.Rotated(0.41f)) * (0.8f * peak * broad.PhaseWarpFraction);
        double small = wave.Dot(Wind.Rotated(-0.41f)) * (0.6f * peak * broad.PhaseWarpFraction);
        for (int n = 0; n <= 3; n++)
        {
            double a = Math.Abs(AngularCoefficient(large, n) * AngularCoefficient(small, 0));
            double b = Math.Abs(AngularCoefficient(large, 0) * AngularCoefficient(small, n));
            Require(Math.Abs(HeightBin(samples, k + wide * n).Magnitude - a) < 0.000001 &&
                Math.Abs(HeightBin(samples, k + fine * n).Magnitude - b) < 0.000001,
                "A broad authored warp folded unresolved angular harmonics into a retained sideband.");
        }
    }

    private static double AngularCoefficient(double beta, int order)
    {
        const int samples = 1024;
        double sum = 0d;
        for (int i = 0; i < samples; i++)
        {
            double angle = Math.Tau * i / samples;
            sum += Math.Cos(beta * Math.Sin(angle) - order * angle);
        }
        return sum / samples;
    }

    private static Complex HeightBin(Vector4[] map, Vector2I cell)
    {
        Complex sum = Complex.Zero;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            double angle = -Math.Tau * (x * cell.X + z * cell.Y) / Side;
            sum += map[z * Side + x].Y * Complex.FromPolarCoordinates(1, angle);
        }
        return sum * (2d / (Side * Side));
    }

    private static WarpPeaks ReadWarpPeaks(Vector4[] map, Vector2I k, Vector2I wide, Vector2I fine)
    {
        var carrier = HeightBin(map, k);
        var large = HeightBin(map, k + wide) / carrier;
        var small = HeightBin(map, k + fine) / carrier;
        var mixed = HeightBin(map, k + wide + fine) / carrier;
        Require(large.Magnitude > 0.05 && small.Magnitude > 0.025 && mixed.Magnitude > 0.001,
            "One carrier must develop both first sidebands and their mixed sideband.");
        Require((mixed - large * small).Magnitude < 0.000001 &&
            (HeightBin(map, k - wide) / carrier + Complex.Conjugate(large)).Magnitude < 0.000001 &&
            (HeightBin(map, k - fine) / carrier + Complex.Conjugate(small)).Magnitude < 0.000001,
            "The conjugate sidebands and the mixed term must describe two phase shifts on the same carrier.");
        return new(carrier, large, small);
    }

    private static void CheckWarpModel(Vector4[] map, WarpPeaks peaks, Vector2I k, Vector2I wide, Vector2I fine,
        float domain, float peak, DetailSeaBandSettings shape)
    {
        var wave = (Vector2)k * (Mathf.Tau / domain);
        float distance = peak * shape.PhaseWarpFraction;
        float betaLarge = wave.Dot(Wind.Rotated(0.41f)) * (0.8f * distance);
        float betaSmall = wave.Dot(Wind.Rotated(-0.41f)) * (0.6f * distance);
        double heightError = 0, slopeError = 0, orbitError = 0;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var cell = new Vector2(x, z);
            double a = Math.Tau / Side * cell.Dot(wide) + peaks.Long.Phase;
            double b = Math.Tau / Side * cell.Dot(fine) + peaks.Short.Phase;
            double phase = Math.Tau / Side * cell.Dot(k) + peaks.Carrier.Phase + betaLarge * Math.Sin(a) + betaSmall * Math.Sin(b);
            var grad = wave + (Mathf.Tau / domain) * ((Vector2)wide * (float)(betaLarge * Math.Cos(a)) +
                (Vector2)fine * (float)(betaSmall * Math.Cos(b)));
            int i = z * Side + x;
            float sine = (float)Math.Sin(phase);
            heightError += Math.Pow(map[i].Y - Math.Cos(phase), 2);
            slopeError += (new Vector2(map[Layer + i].Y, map[2 * Layer + i].Y) + sine * grad).LengthSquared();
            orbitError += (new Vector2(map[i].X, map[i].Z) + shape.OrbitGain * sine * wave.Normalized()).LengthSquared();
        }
        double height = Math.Sqrt(heightError) / Side, slope = Math.Sqrt(slopeError) / Side, orbit = Math.Sqrt(orbitError) / Side;
        Require(height < 0.0003 && slope < 0.0006 * wave.Length() && orbit < 0.0003,
            $"The band-limited wave departed from the directly warped height, slope or orbit: {height}, {slope}, {orbit}.");
        GD.Print($"Two-scale analytic surface RMS errors: height {height:F7} m, slope {slope:F7}, orbit {orbit:F7} m.");
    }

    private void CheckWarpLoopAndEdge(FftSeaSpectrum.Band band, float domain, float peak, DetailSeaBandSettings shape,
        Vector2I k, Vector2I wide, Vector2I fine)
    {
        const float period = 47.5f, dt = 1f / 32f;
        var repeating = Spectrum(band, domain, peak, shape, period);
        var zero = ReadWarpPeaks(OneCarrier(repeating, k, 0f), k, wide, fine);
        var ahead = ReadWarpPeaks(OneCarrier(repeating, k, dt), k, wide, fine);
        var behind = ReadWarpPeaks(OneCarrier(repeating, k, period - dt), k, wide, fine);
        Require((ahead.Long / zero.Long - Complex.Conjugate(behind.Long / zero.Long)).Magnitude < 0.00001 &&
            (ahead.Short / zero.Short - Complex.Conjugate(behind.Short / zero.Short)).Magnitude < 0.00001,
            "Both modulator phases must approach the loop seam continuously.");
        var outer = new Vector2I(29, 30);
        var high = Spectrum(band, domain, peak, shape with { ShortWaveCutoffRatio = 10f });
        var edge = OneCarrier(high, outer, 0.625f);
        Require(HeightBin(edge, outer + fine).Magnitude < 0.000001 && HeightBin(edge, outer - fine).Magnitude > 0.0001,
            "The edge carrier must retain its inward sideband and discard its unresolved outward sideband.");
    }

    private void CheckLongLoop()
    {
        var swell = FftSeaSpectrum.CreateOffshore(_plan, 512f, Seed, 11f);
        var seeds = new Vector4[swell.ModeCount];
        swell.WriteOffshoreSeeds(OffshoreSwellState.Fair, seeds);
        var first = new FftSeaSpectrum.SnapshotBuffer();
        var later = new FftSeaSpectrum.SnapshotBuffer();
        swell.WriteSnapshot(0.375f, 0.2f, seeds, first);
        swell.WriteSnapshot(11.375f, 0.2f, seeds, later);
        CheckWrapAndDerivatives(first.Samples.Span, 512f);
        Require(first.Samples.Span.SequenceEqual(later.Samples.Span), "The dynamic offshore sources did not loop.");
        var local = new FftSeaSpectrum(_plan, 80f, 10f, Wind, Seed, band: FftSeaSpectrum.Band.LocalWindSea, repeatSeconds: 11f);
        Require(local.Snapshot(0.375f).AsSpan().SequenceEqual(local.Snapshot(11.375f)), "The original wind band did not loop.");
    }

    private static void Measure(FftSeaSpectrum spectrum, FftSeaSpectrum.Band band)
    {
        const int frames = 64;
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        var times = new double[frames];
        for (int i = 0; i < frames; i++) spectrum.WriteSnapshot(i / FftSea.SnapshotHz, 0.5f, null, buffer);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            spectrum.WriteSnapshot(i / FftSea.SnapshotHz, 0.5f, null, buffer);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Array.Sort(times);
        GD.Print($"{band} unit RMS atlas at t={((frames - 1) / FftSea.SnapshotHz):F3}s: height {Rms(buffer.Samples.Span, 0, 1):F4}, " +
            $"x/z slope {Rms(buffer.Samples.Span, Layer, 1):F4}/{Rms(buffer.Samples.Span, 2 * Layer, 1):F4}; CPU P50/P95 {times[31]:F3}/{times[60]:F3} ms, allocated {bytes} B.");
        Require(bytes == 0, "The warmed detail snapshot allocated managed memory.");
    }

    private static double Rms(ReadOnlySpan<Vector4> values, int offset, int lane)
    {
        double sum = 0;
        for (int i = 0; i < Side * Side; i++) sum += Math.Pow(values[offset + i][lane], 2);
        return Math.Sqrt(sum / (Side * Side));
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
