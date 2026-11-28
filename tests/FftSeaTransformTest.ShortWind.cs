using Godot;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

public partial class FftSeaTransformTest
{
    private const int WindSide = FftSea.Side;
    private const int WindLayer = FftSeaSpectrum.LayerSamples;

    private static FftSeaSpectrum ShortWindSpectrum() => new(new FftSeaTransform(FftSea.Side),
        FftSea.DomainM.Y, FftSea.PeakLengthM.Y, Wind.Normalized(), FftSea.ShortSeed, band: FftSeaSpectrum.Band.LocalWindSea);

    private void CheckShortWindDerivatives()
    {
        var spectrum = ShortWindSpectrum();
        CheckFiveMeterWave(spectrum);
        var weights = DerivativeDftWeights();
        var direction = new FftSeaSpectrum.DirectionalWeights(spectrum);
        direction.Retarget(Vector2.FromAngle(2.1f));
        var seeds = new Vector4[spectrum.ModeCount];
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        foreach (float storm in new[] { 0f, 0.45f, 1f })
        {
            direction.WriteSnapshotSeeds(storm, seeds);
            spectrum.WriteSnapshot(3.37f + storm / FftSea.SnapshotHz, storm, seeds, buffer);
            CheckWindDftSamples(buffer.Samples, weights);
        }
        var lower = spectrum.Snapshot(7f / FftSea.SnapshotHz, 0.45f);
        var upper = spectrum.Snapshot(8f / FftSea.SnapshotHz, 0.45f);
        for (int i = 0; i < lower.Length; i++) lower[i] = lower[i].Lerp(upper[i], 0.37f);
        CheckWindDftSamples(lower, weights);
        ReportShortWindCompression(spectrum.Snapshot(3.37f, 1f));
    }

    private void CheckFiveMeterWave(FftSeaSpectrum spectrum)
    {
        const int axialMode = 16;
        int index = -1;
        for (int i = 0; i < spectrum.ModeCount; i++)
            if (spectrum.PositiveModes[i] == axialMode) index = i;
        if (index < 0) throw new InvalidOperationException("The 5 m regression mode is missing.");
        var seeds = new Vector4[spectrum.ModeCount];
        seeds[index].X = WindSide * WindSide * 0.5f;
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        spectrum.WriteSnapshot(0f, 0f, seeds, buffer);
        var samples = buffer.Samples;
        float k = Mathf.Tau * axialMode / FftSea.DomainM.Y;
        Check(Mathf.Abs(samples[0].Y - 1f) < Tolerance && Mathf.Abs(samples[2].Y + 1f) < Tolerance,
            "The 5 m probe must sample the crest and trough at nodes zero and two.");
        Check(Mathf.Abs(samples[WindLayer + 1].Y + k) < Tolerance, "The 5 m height derivative lost short-wave energy.");
        Check(Mathf.Abs(samples[WindLayer].X + k) < Tolerance && Mathf.Abs(samples[WindLayer + 2].X - k) < Tolerance,
            "Horizontal compression must peak at the 5 m crest and reverse at its trough.");
        ShortWindDerivativeReference.WriteCentralDifferences(samples);
        float centralRatio = -samples[WindLayer + 1].Y / k;
        Check(Mathf.Abs(centralRatio - 2f / Mathf.Pi) < Tolerance, "The 5 m finite-difference control has the wrong response.");
        GD.Print($"SHORT_WIND_5M analytic_slope={k:F6} central_slope={centralRatio * k:F6} response={centralRatio:F6}");
    }

    private static double[] DerivativeDftWeights()
    {
        // A direct real DFT of one line. DC and Nyquist cosines have zero derivative at its nodes.
        var weights = new double[WindSide];
        for (int offset = 0; offset < WindSide; offset++)
        for (int k = 1; k < WindSide / 2; k++)
            weights[offset] += 2d / WindSide * (Math.Tau * k / FftSea.DomainM.Y) * Math.Sin(Math.Tau * k * offset / WindSide);
        return weights;
    }

    private void CheckWindDftSamples(Vector4[] samples, double[] weights)
    {
        foreach (var node in new Vector2I[] { new(0, 0), new(3, 19), new(35, 41), new(63, 63) })
        {
            var dx = Vector4.Zero;
            var dz = Vector4.Zero;
            for (int offset = 0; offset < WindSide; offset++)
            {
                dx += samples[node.Y * WindSide + (node.X + offset) % WindSide] * (float)weights[offset];
                dz += samples[((node.Y + offset) % WindSide) * WindSide + node.X] * (float)weights[offset];
            }
            dx.W = dz.Y;
            int i = node.Y * WindSide + node.X;
            Check(samples[WindLayer + i].DistanceTo(dx) < Tolerance && samples[2 * WindLayer + i].DistanceTo(dz) < Tolerance,
                "A short-wind derivative differs from direct DFT of this snapshot's displacement.");
        }
        for (int layer = 0; layer < FftSeaSpectrum.LayersPerTile; layer++)
            Check(samples.AsSpan(layer * WindLayer, WindSide).SequenceEqual(samples.AsSpan(layer * WindLayer + WindSide * WindSide, WindSide)),
                "A short-wind displacement or derivative row does not wrap.");
    }

    private void ReportShortWindCompression(Vector4[] spectral)
    {
        var central = (Vector4[])spectral.Clone();
        ShortWindDerivativeReference.WriteCentralDifferences(central);
        var power = Vector2.Zero;
        int kept = 0, added = 0, removed = 0;
        for (int i = 0; i < WindSide * WindSide; i++)
        {
            var a = ShortWindSlopeAndCompression(central, i);
            var b = ShortWindSlopeAndCompression(spectral, i);
            power += new Vector2(a.X, b.X);
            if (spectral[i].Y <= 0f) continue;
            // This isolates the deep-water squall compression gate, before the full material's other foam sources.
            const float squallCompressionOnset = 0.098f;
            if (a.Y > squallCompressionOnset && b.Y > squallCompressionOnset) kept++;
            else if (a.Y > squallCompressionOnset) removed++;
            else if (b.Y > squallCompressionOnset) added++;
        }
        var rms = new Vector2(Mathf.Sqrt(power.X), Mathf.Sqrt(power.Y)) / WindSide;
        GD.Print($"SHORT_WIND_GRID cells={WindSide * WindSide} slope_rms_central={rms.X:F6} spectral={rms.Y:F6} compressed_crest_overlap={kept} added={added} removed={removed}");
    }

    private static Vector2 ShortWindSlopeAndCompression(Vector4[] data, int i)
    {
        float gain = FftSea.StormRmsM.Y;
        const float orbitalSteepness = 0.8f;
        var dx = data[WindLayer + i] * gain;
        var dz = data[2 * WindLayer + i] * gain;
        float slopePower = dx.Y * dx.Y + dz.Y * dz.Y;
        dx *= orbitalSteepness;
        dz *= orbitalSteepness;
        return new(slopePower, 1f - ((1f + dx.X) * (1f + dz.Z) - dx.Z * dz.X));
    }

    private void BenchmarkShortWind()
    {
        var spectrum = ShortWindSpectrum();
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        var timings = new double[BenchmarkFrames];
        for (int frame = 0; frame < BenchmarkFrames; frame++)
            spectrum.WriteSnapshot(frame / FftSea.SnapshotHz, 0.7f, null, buffer);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < timings.Length; frame++)
        {
            long start = Stopwatch.GetTimestamp();
            spectrum.WriteSnapshot(frame / FftSea.SnapshotHz, 0.7f, null, buffer);
            timings[frame] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(bytes == 0, "A warmed short-wind snapshot allocated managed memory.");
        Array.Sort(timings);
        GD.Print($"SHORT_WIND_CPU n={timings.Length} p50_us={timings[timings.Length / 2]:F1} p95_us={timings[19 * timings.Length / 20]:F1} bytes={bytes}");
        GD.Print($"SHORT_WIND_DISPLACEMENT sha256={DisplacementDigest(spectrum, buffer)}");
    }

    private static string DisplacementDigest(FftSeaSpectrum spectrum, FftSeaSpectrum.SnapshotBuffer buffer)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (time, storm) in new[] { (0f, 0f), (3.37f, 0.45f), (280.125f, 1f) })
        {
            spectrum.WriteSnapshot(time, storm, null, buffer);
            digest.AppendData(MemoryMarshal.AsBytes(buffer.Samples.AsSpan(0, WindLayer)));
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }
}
