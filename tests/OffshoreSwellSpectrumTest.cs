using Godot;
using System;
using System.Threading.Tasks;

public partial class OffshoreSwellSpectrumTest : AsyncSceneTest
{
    private const int Side = FftSeaSpectrum.Resolution;
    private const int Seed = 51893;
    private const float Tolerance = 0.0001f;
    private static readonly Vector2 Bearing = new Vector2(0.87f, -0.46f).Normalized();
    private static readonly SwellSource Primary = new(Bearing, 8.35f, 3.6f, 42f);
    private static readonly SwellSource Secondary = new(-Bearing, 7.25f, 2.7f, 28f);

    protected override Task RunTest()
    {
        foreach (float domain in new[] { 384f, 512f })
        {
            var plan = new FftSeaTransform(Side);
            var spectrum = FftSeaSpectrum.CreateOffshore(plan, domain, Seed);
            CheckSources(spectrum);
            ReportFairSwell(domain, spectrum);
            CheckTransition(spectrum);
            CheckReproducibility(spectrum, FftSeaSpectrum.CreateOffshore(plan, domain, Seed));
        }
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckSources(FftSeaSpectrum spectrum)
    {
        var primaryOnly = new OffshoreSwellState(Primary, OffshoreSwellState.Calm.Secondary);
        var secondaryOnly = new OffshoreSwellState(OffshoreSwellState.Calm.Primary, Secondary);
        var primary = Measure(spectrum, ReadSeeds(spectrum, primaryOnly));
        var secondary = Measure(spectrum, ReadSeeds(spectrum, secondaryOnly));
        CheckSource(primary, Primary);
        CheckSource(secondary, Secondary);
        var combinedState = new OffshoreSwellState(Primary, Secondary);
        var combinedSeeds = ReadSeeds(spectrum, combinedState);
        var combined = Measure(spectrum, combinedSeeds);
        Require(combined.ForwardShare > 0.5f && combined.ForwardShare < 0.8f,
            $"Opposing swell lost one of its travelling lobes, forward share {combined.ForwardShare:F3}.");
        CheckSignificantHeight(spectrum, combinedState, combinedSeeds);

        var narrow = new SwellSource(Bearing, SwellSource.MaximumPeriodSeconds, 1f, float.MaxValue);
        var narrowSeeds = ReadSeeds(spectrum, new(narrow, OffshoreSwellState.Calm.Secondary));
        Require(Math.Abs(SeedVariance(narrowSeeds) - 1) < Tolerance, "A narrow long swell lost its normalization.");
    }

    private static void CheckSource(SpectralMoments moments, SwellSource source)
    {
        Require(moments.Direction.Dot(source.Heading) > 0.85f,
            $"The travelling spectrum missed its heading, first moment {moments.Direction}.");
        Require(Math.Abs(moments.Period - source.PeakPeriodSeconds) < source.PeakPeriodSeconds * 0.10f,
            $"The mean period {moments.Period:F2}s drifted from the {source.PeakPeriodSeconds:F2}s peak.");
    }

    private static void ReportFairSwell(float domain, FftSeaSpectrum spectrum)
    {
        var seeds = ReadSeeds(spectrum, OffshoreSwellState.Fair);
        const double comparisonDistance = (int)SwellDomainSize.Meters384;
        double power = 0, squaredPower = 0, covarianceX = 0, covarianceZ = 0;
        for (int i = 0; i < seeds.Length; i++)
        {
            var pair = seeds[i];
            double forward = pair.X * pair.X + pair.Y * pair.Y;
            double reverse = pair.Z * pair.Z + pair.W * pair.W;
            double total = forward + reverse;
            power += total;
            squaredPower += forward * forward + reverse * reverse;
            int index = spectrum.PositiveModes[i];
            int x = index % Side;
            if (x > Side / 2) x -= Side;
            double phaseStep = Math.Tau * comparisonDistance / domain;
            covarianceX += total * Math.Cos(phaseStep * x);
            covarianceZ += total * Math.Cos(phaseStep * (index / Side));
        }
        GD.Print($"Fair swell {domain:F0} m: effective modes {power * power / squaredPower:F2}, "
            + $"384 m axial height correlations X/Z {covarianceX / power:F3}/{covarianceZ / power:F3}.");
    }

    private static void CheckSignificantHeight(FftSeaSpectrum spectrum, OffshoreSwellState state, Vector4[] seeds)
    {
        const int snapshots = 36;
        const float intervalSeconds = 1.173f;
        var buffer = new FftSeaSpectrum.SnapshotBuffer();
        double power = 0;
        for (int snapshot = 0; snapshot < snapshots; snapshot++)
        {
            spectrum.WriteSnapshot(snapshot * intervalSeconds, 0, seeds, buffer);
            foreach (var sample in buffer.Samples.Span[..(Side * Side)])
                power += sample.Y * sample.Y;
        }
        float expected = float.Hypot(Primary.SignificantHeightMeters, Secondary.SignificantHeightMeters);
        float measured = 4 * state.RmsMeters * (float)Math.Sqrt(power / (snapshots * Side * Side));
        Require(Math.Abs(measured - expected) < expected * 0.03f,
            $"The combined significant height was {measured:F3}m, expected {expected:F3}m.");
        GD.Print($"Offshore spectrum {spectrum.ModeCount} modes, opposing swell Hs {measured:F3}m.");
        spectrum.WriteSnapshot(0, 0, new Vector4[spectrum.ModeCount], buffer);
        foreach (var sample in buffer.Samples.Span)
            Require(sample == Vector4.Zero, "A zero-energy snapshot retained samples from the prior swell.");
    }

    private static void CheckReproducibility(FftSeaSpectrum spectrum, FftSeaSpectrum copy)
    {
        var primary = new OffshoreSwellState(Primary, OffshoreSwellState.Calm.Secondary);
        var secondary = new OffshoreSwellState(OffshoreSwellState.Calm.Primary, Primary);
        var first = ReadSeeds(spectrum, primary);
        Require(first.AsSpan().SequenceEqual(ReadSeeds(copy, primary)), "Identical swell seeds changed their phases.");
        Require(!first.AsSpan().SequenceEqual(ReadSeeds(spectrum, secondary)), "The two swell sources shared a phase seed.");

        var opposing = new OffshoreSwellState(Primary, Secondary);
        var oppositeOnly = new OffshoreSwellState(OffshoreSwellState.Calm.Primary, Secondary);
        var second = ReadSeeds(spectrum, oppositeOnly);
        var combined = ReadSeeds(spectrum, opposing);
        for (int i = 0; i < combined.Length; i++)
            second[i] = first[i] * Primary.SignificantHeightMeters + second[i] * Secondary.SignificantHeightMeters;
        float scale = (float)(1 / Math.Sqrt(SeedVariance(second)));
        for (int i = 0; i < combined.Length; i++)
            Require(combined[i].DistanceTo(second[i] * scale) < 10 * Tolerance,
                "Enabling the other source changed the first source's normalized shape.");
    }

    private static void CheckTransition(FftSeaSpectrum spectrum)
    {
        var start = new OffshoreSwellState(Primary, OffshoreSwellState.Calm.Secondary);
        var target = new OffshoreSwellState(OffshoreSwellState.Calm.Primary, Secondary);
        var history = new OffshoreSwellHistory(spectrum, start);
        var current = new Vector4[spectrum.ModeCount];
        var forecast = new Vector4[spectrum.ModeCount];
        history.SetTarget(target);
        history.WriteSeeds(12f, forecast);
        history.Advance(12f);
        history.SetTarget(target);
        history.WriteSeeds(0, current);
        Require(current.AsSpan().SequenceEqual(forecast), "The midpoint forecast changed when its time became current.");
        Require(Math.Abs(SeedVariance(current) - 1) < Tolerance, "The midpoint shape lost its unit RMS normalization.");
        Require(Math.Abs(history.RmsAt(0) - (start.RmsMeters + target.RmsMeters) / 2) < Tolerance,
            "The transition changed the requested RMS envelope.");
        Require(Math.Abs(history.HeadingAt(0).Dot(Primary.Heading)) < Tolerance,
            "The reference heading was discontinuous between opposing directions.");
        Require(history.PeakLengthAt(24) == Secondary.PeakLengthMeters, "The secondary-only state reported the disabled peak.");
        CheckInterruptedTransition(history, current, forecast);
    }

    private static void CheckInterruptedTransition(OffshoreSwellHistory history, Vector4[] current, Vector4[] forecast)
    {
        float rms = history.RmsAt(0);
        var heading = history.HeadingAt(0);
        float peak = history.PeakLengthAt(0);
        history.SetTarget(OffshoreSwellState.Storm);
        history.Advance(0);
        history.WriteSeeds(0, forecast);
        Require(current.AsSpan().SequenceEqual(forecast), "Interrupting a transition replaced the current coefficients.");
        Require(rms == history.RmsAt(0) && heading == history.HeadingAt(0) && peak == history.PeakLengthAt(0),
            "Interrupting a transition snapped the current metadata.");
        history.Advance(100);
        history.WriteSeeds(-30, current);
        history.Reset(OffshoreSwellState.Storm);
        history.WriteSeeds(0, forecast);
        Require(current.AsSpan().SequenceEqual(forecast), "A large advance mispredicted a settled endpoint.");
        history.Reset(OffshoreSwellState.Calm);
        var narrowCalm = new SwellSource(Bearing, SwellSource.MaximumPeriodSeconds, 0f, 100f);
        history.SetTarget(new(narrowCalm, OffshoreSwellState.Calm.Secondary));
        history.Advance(5);
        history.WriteSeeds(0, current);
        Require(history.RmsAt(0) == 0 && SeedVariance(current) == 0, "A calm-to-calm transition created energy.");
    }

    private readonly record struct SpectralMoments(Vector2 Direction, float Period, float ForwardShare);

    private static SpectralMoments Measure(FftSeaSpectrum spectrum, Vector4[] seeds)
    {
        var direction = Vector2.Zero;
        float power = 0;
        float angularFrequency = 0;
        float towardBearing = 0;
        for (int i = 0; i < seeds.Length; i++)
        {
            var mode = spectrum.PropagationModes[i];
            var axis = new Vector2(mode.X, mode.Y);
            var pair = seeds[i];
            float forward = pair.X * pair.X + pair.Y * pair.Y;
            float reverse = pair.Z * pair.Z + pair.W * pair.W;
            power += forward + reverse;
            direction += axis * (forward - reverse);
            angularFrequency += mode.Z * (forward + reverse);
            towardBearing += axis.Dot(Bearing) >= 0 ? forward : reverse;
        }
        return new(direction / power, Mathf.Tau * power / angularFrequency, towardBearing / power);
    }

    private static double SeedVariance(ReadOnlySpan<Vector4> seeds)
    {
        double power = 0;
        foreach (var seed in seeds) power += seed.LengthSquared();
        const double samples = Side * Side;
        return 2 * power / (samples * samples);
    }

    private static Vector4[] ReadSeeds(FftSeaSpectrum spectrum, OffshoreSwellState state)
    {
        var seeds = new Vector4[spectrum.ModeCount];
        new OffshoreSwellHistory(spectrum, state).WriteSeeds(0, seeds);
        return seeds;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
