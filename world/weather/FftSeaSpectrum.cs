using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public sealed partial class FftSeaSpectrum
{
    public enum Band { OffshoreSwell, LocalWindSea, WindChop, WindRipple }
    public const int Resolution = 64;
    public const float Gravity = 9.81f;
    public const float PeakEnhancement = 3.3f;
    public const float LowFrequencyWidth = 0.09f;
    public const float HighFrequencyWidth = 0.14f;
    private static readonly Vector2 OffshoreTail = new(1.30f, 2.05f);
    private static readonly Vector2 LocalWindTail = new(1.85f, 3.0f);
    private const float StormSwellOrbitGain = 1.18f;
    private const float StormWindSeaOrbitGain = 1.09f;
    public const int LayerRows = Resolution + 1;
    public const int LayerSamples = Resolution * LayerRows;
    public const int LayersPerTile = 3;
    internal const int TileSamples = LayersPerTile * LayerSamples;
    private readonly FftSeaTransform _plan;
    private readonly float[] _waveNumbers;
    private readonly float _inverseCellArea;
    private readonly Vector2 _wavenumberCutoff;
    private readonly bool _localWindSea;
    private readonly float _repeatSeconds;
    private readonly (SeaSystem Fair, SeaSystem Squall) _systems;
    private readonly List<Vector4> _stormSeeds = new();
    private readonly float _commonPower;
    internal IReadOnlyList<Vector4> SeedsModes => _seeds;
    private readonly List<Vector4> _seeds = new();
    internal int ModeCount => _propagation.Count;
    internal IReadOnlyList<Vector3> PropagationModes => _propagation;
    private readonly List<Vector3> _propagation = new();
    internal IReadOnlyList<int> PositiveModes => _positive;
    private readonly List<int> _positive = new();
    private readonly List<int> _negative = new();
    private readonly record struct WindMode(Vector4 Phase, Vector2 FairPower, Vector2 StormPower);
    private readonly List<WindMode> _windModes = new();

    // The shorter, oblique system brings a different group velocity into the same transform.
    private readonly record struct SeaSystem(float PrimaryBearing, float CrossingBearing, float CrossingLengthRatio,
        float CrossingShare, float PrimarySpreadPower, float CrossingSpreadPower);
    private static readonly SeaSystem FairSwell = new(-0.62f, 0.08f, 0.76f, 0.21f, 22.0f, 14.0f);
    private static readonly SeaSystem SquallSwell = new(-0.37f, 0.34f, 0.78f, 0.27f, 24.0f, 16.0f);
    private static readonly SeaSystem FairWindSea = new(0.0f, 0.48f, 0.88f, 0.19f, 6.0f, 5.0f);
    private static readonly SeaSystem SquallWindSea = new(0.0f, 0.32f, 0.86f, 0.10f, 12.0f, 8.0f);

    // The swell peak is offset from its slowly evolving wind axis.
    internal static Vector2 OffshoreSwellHeading(Vector2 sourceHeading, float stormWeight)
    {
        if (!sourceHeading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(sourceHeading));
        if (!float.IsFinite(stormWeight) || stormWeight < 0 || stormWeight > 1)
            throw new ArgumentOutOfRangeException(nameof(stormWeight));
        return sourceHeading.Rotated(Mathf.Lerp(FairSwell.PrimaryBearing, SquallSwell.PrimaryBearing, stormWeight));
    }

    public FftSeaSpectrum(FftSeaTransform plan, float domainM, float peakLength, Vector2 wind, int randomSeed,
        float? stormPeakLength = null, Band band = Band.OffshoreSwell, DetailSeaBandSettings? detailSettings = null,
        float repeatSeconds = 0f) : this(plan, domainM, repeatSeconds)
    {
        float stormPeak = stormPeakLength ?? peakLength;
        if (!(domainM > peakLength && peakLength > 0.0f && domainM > stormPeak && stormPeak > 0.0f))
            throw new InvalidOperationException("The spectral peak must fit inside its periodic domain.");
        if (!wind.IsNormalized())
            throw new InvalidOperationException("Directional spectra require a unit wind vector.");
        _detail = ChooseDetailSettings(band, detailSettings);
        _localWindSea = band != Band.OffshoreSwell;
        _wavenumberCutoff = _localWindSea ? LocalWindTail : OffshoreTail;
        _systems = band switch
        {
            Band.OffshoreSwell => (FairSwell, SquallSwell),
            Band.LocalWindSea => (FairWindSea, SquallWindSea),
            Band.WindChop or Band.WindRipple => (FairWindSea, SquallWindSea),
            _ => throw new ArgumentOutOfRangeException(nameof(band)),
        };
        if (_detail.HasValue) BuildDetailModes(domainM, peakLength, wind, randomSeed);
        else
        {
            BuildModes(domainM, new Vector2(peakLength, stormPeak), wind, randomSeed);
            NormalizeVariance(_seeds);
            NormalizeVariance(_stormSeeds);
        }
        _commonPower = SharedPower(_seeds, _stormSeeds);
    }

    private FftSeaSpectrum(FftSeaTransform plan, float domainM, float repeatSeconds)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!(float.IsFinite(domainM) && domainM > 0))
            throw new InvalidOperationException("The periodic domain must be positive and finite.");
        if (!float.IsFinite(repeatSeconds) || repeatSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(repeatSeconds));
        _repeatSeconds = repeatSeconds;
        _plan = plan;
        _waveNumbers = BuildDerivativeWaveNumbers(domainM);
        float cellsPerMeter = Resolution / domainM;
        _inverseCellArea = cellsPerMeter * cellsPerMeter;
    }

    private void BuildModes(float domainM, Vector2 peaks, Vector2 wind, int randomSeed)
    {
        using var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)randomSeed;
        float waveNumberStep = Mathf.Tau / domainM;
        foreach (var cell in TravellingCells())
            AddMode((Vector2)cell * waveNumberStep, peaks, wind, cell, rng);
    }

    private static IEnumerable<Vector2I> TravellingCells()
    {
        const int half = Resolution / 2;
        for (int row = 0; row < half; row++)
        {
            for (int column = 0; column < Resolution; column++)
            {
                if (column == half || row == 0 && (column == 0 || column > half))
                    continue;
                yield return new Vector2I(column < half ? column : column - Resolution, row);
            }
        }
    }

    private static float[] BuildDerivativeWaveNumbers(float domainM)
    {
        var numbers = new float[Resolution];
        float step = Mathf.Tau / domainM;
        // The even grid's DC and unpaired Nyquist bins have no real-valued nodal derivative.
        for (int mode = 1; mode < Resolution / 2; mode++)
        {
            numbers[mode] = mode * step;
            numbers[Resolution - mode] = -numbers[mode];
        }
        return numbers;
    }

    private void FillDirection(Vector2 heading, List<Vector4> fairSeeds, List<Vector4> stormSeeds, float? speed)
    {
        if (!heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (_detail.HasValue)
        {
            FillDetailDirection(heading, speed ?? AirConditions.FairSpeed, false, fairSeeds);
            FillDetailDirection(heading, speed ?? AirConditions.GaleSpeed, true, stormSeeds);
            return;
        }
        fairSeeds.Clear();
        stormSeeds.Clear();
        var fair = Bearings(heading, _systems.Fair);
        var storm = Bearings(heading, _systems.Squall);
        for (int i = 0; i < _windModes.Count; i++)
        {
            var mode = _windModes[i];
            var direction = new Vector2(_propagation[i].X, _propagation[i].Y);
            fairSeeds.Add(mode.Phase * TravellingWeights(mode.FairPower, direction, fair, _systems.Fair));
            stormSeeds.Add(mode.Phase * TravellingWeights(mode.StormPower, direction, storm, _systems.Squall));
        }
        NormalizeVariance(fairSeeds);
        NormalizeVariance(stormSeeds);
    }

    internal sealed class DirectionalWeights(FftSeaSpectrum basis)
    {
        private readonly List<Vector4> _fair = new(basis._seeds);
        private readonly List<Vector4> _storm = new(basis._stormSeeds);
        private float _commonPower = basis._commonPower;

        internal void Retarget(Vector2 heading, float? windSpeedMps = null)
        {
            basis.FillDirection(heading, _fair, _storm, windSpeedMps);
            _commonPower = SharedPower(_fair, _storm);
        }

        internal void WriteWindTarget(float storm, Span<Vector4> target)
        {
            RequireStorage(target);
            // Wind history uses the normalized storm weights directly at the endpoint.
            if (storm == 1f) CollectionsMarshal.AsSpan(_storm).CopyTo(target);
            else WriteBlendedSeeds(storm, target);
        }

        internal void WriteSnapshotSeeds(float storm, Span<Vector4> target)
        {
            RequireStorage(target);
            WriteBlendedSeeds(storm, target);
        }

        private void WriteBlendedSeeds(float storm, Span<Vector4> target)
        {
            float gain = InterpolationGain(storm, _commonPower);
            for (int i = 0; i < target.Length; i++)
                target[i] = BlendSeed(_fair[i], _storm[i], storm, gain);
        }

        private void RequireStorage(Span<Vector4> target)
        {
            if (target.Length != _fair.Count) throw new ArgumentException("Seed storage must cover every spectral mode.", nameof(target));
        }
    }

    internal sealed class SnapshotBuffer(Memory<Vector4> samples)
    {
        internal SnapshotBuffer() : this(new Vector4[TileSamples]) { }

        internal Vector4[] Frequencies { get; } = new Vector4[Resolution * Resolution];
        internal Vector4[] Spatial { get; } = new Vector4[Resolution * Resolution];
        internal Memory<Vector4> Samples { get; } = samples.Length == TileSamples ? samples
            : throw new ArgumentException("Snapshot storage must cover one cascade.", nameof(samples));
    }

    public Vector4[] Snapshot(double seconds, float storm = 0.0f)
    {
        var samples = new Vector4[TileSamples];
        var buffer = new SnapshotBuffer(samples);
        WriteSnapshot(seconds, storm, null, buffer);
        return samples;
    }

    internal void WriteSnapshot(double seconds, float storm, IReadOnlyList<Vector4> seeds, SnapshotBuffer buffer, float swellFraction = 0f)
    {
        if (!double.IsFinite(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        ArgumentNullException.ThrowIfNull(buffer);
        if (seeds != null && seeds.Count != ModeCount)
            throw new ArgumentException("Snapshot seeds must cover the spectrum's modes.", nameof(seeds));
        float orbitGain = _detail?.OrbitGain ?? Mathf.Lerp(1, _localWindSea ? StormWindSeaOrbitGain : StormSwellOrbitGain, storm);
        if (_repeatSeconds > 0f) seconds = PhaseWithinPeriod(seconds, _repeatSeconds);
        // Modes excluded by this spectrum must have the same zero value as a fresh frequency grid.
        Array.Clear(buffer.Frequencies);
        if (_offshoreModes is null)
            WriteWindFrequencies(buffer, seconds, storm, seeds, orbitGain, swellFraction);
        else
        {
            RequireStormWeight(storm);
            if (!WriteOffshoreFrequencies(buffer.Frequencies, seconds, orbitGain, seeds))
            {
                buffer.Samples.Span.Clear();
                return;
            }
        }
        _plan.InversePair(buffer.Frequencies, buffer.Spatial);
        WriteDifferentiatedAtlas(buffer);
        DuplicateFirstRows(buffer.Samples.Span);
    }

    private void WriteWindFrequencies(SnapshotBuffer buffer, double seconds, float storm, IReadOnlyList<Vector4> seeds,
        float orbitGain, float swellFraction)
    {
        if (swellFraction < 1f)
        {
            WriteFrequencies(buffer.Frequencies, seconds, storm, orbitGain, seeds);
            if (_detail.HasValue) ApplyDetailGroups(buffer, seconds, storm, seeds);
        }
        if (swellFraction > 0f) AddBackgroundShortSwell(buffer.Frequencies, seconds, swellFraction, orbitGain);
    }

    private static double PhaseWithinPeriod(double seconds, double period)
    {
        double phase = seconds % period;
        return phase < 0d ? phase + period : phase;
    }

    private void WriteFrequencies(Vector4[] frequencies, double seconds, float storm, float orbitGain,
        IReadOnlyList<Vector4> windSeeds)
    {
        float gain = InterpolationGain(storm, _commonPower);
        for (int mode = 0; mode < _seeds.Count; mode++)
        {
            var seedPair = windSeeds == null ? BlendSeed(_seeds[mode], _stormSeeds[mode], storm, gain) : windSeeds[mode];
            WriteFrequency(frequencies, mode, seconds, orbitGain, seedPair);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteFrequency(Vector4[] frequencies, int mode, double seconds, float orbitGain, Vector4 seedPair)
    {
        FrequencyPair(mode, seconds, orbitGain, seedPair, out var positive, out var negative);
        frequencies[_positive[mode]] = positive;
        frequencies[_negative[mode]] = negative;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void FrequencyPair(int mode, double seconds, float orbitGain, Vector4 seedPair, out Vector4 positive, out Vector4 negative)
    {
        var travel = _propagation[mode];
        var phase = UnitPhasor(travel.Z * seconds);
        float c = phase.X, s = phase.Y;
        var realH = (seedPair.X + seedPair.Z) * c + (seedPair.Y + seedPair.W) * s;
        var imagH = (seedPair.Y - seedPair.W) * c + (seedPair.Z - seedPair.X) * s;
        // Horizontal compression sharpens the displaced crest while the measured height spectrum keeps its energy.
        var orbitX = travel.X * orbitGain;
        var orbitZ = travel.Y * orbitGain;
        // IFFT(H + iDx) yields two real fields together, while the second complex lane carries Dz.
        positive = new Vector4(realH * (1.0f - orbitX), imagH * (1.0f - orbitX), -orbitZ * imagH, orbitZ * realH);
        negative = new Vector4(realH * (1.0f + orbitX), -imagH * (1.0f + orbitX), -orbitZ * imagH, -orbitZ * realH);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector2 UnitPhasor(double radians)
    {
        var (sine, cosine) = Math.SinCos(radians);
        return new((float)cosine, (float)sine);
    }

    private static void RequireStormWeight(float storm)
    {
        if (!float.IsFinite(storm) || storm < 0.0f || storm > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(storm));
    }

    private static float InterpolationGain(float storm, float commonPower)
    {
        RequireStormWeight(storm);
        // Shared phases preserve trajectories; covariance keeps the requested variance through a heading change.
        return 1.0f / Mathf.Sqrt(1.0f - 2.0f * storm * (1.0f - storm) * (1.0f - commonPower));
    }

    private static Vector4 BlendSeed(Vector4 fair, Vector4 stormSeed, float storm, float gain) =>
        storm == 0f ? fair : fair.Lerp(stormSeed, storm) * gain;

    private void WriteDifferentiatedAtlas(SnapshotBuffer buffer)
    {
        var samples = buffer.Samples.Span;
        var dx = samples.Slice(LayerSamples, Resolution * Resolution);
        var dz = samples.Slice(2 * LayerSamples, Resolution * Resolution);
        WriteDisplacementAndCurvature(buffer.Spatial, samples);
        // Both packed complex lanes admit the same i·k derivative. The output layers double as scratch.
        for (int z = 0; z < Resolution; z++)
        for (int x = 0; x < Resolution; x++)
        {
            int i = z * Resolution + x;
            var f = buffer.Frequencies[i];
            var rotated = new Vector4(-f.Y, f.X, -f.W, f.Z);
            dx[i] = rotated * _waveNumbers[x];
            dz[i] = rotated * _waveNumbers[z];
        }
        _plan.InversePair(dx, buffer.Frequencies);
        _plan.InversePair(dz, buffer.Spatial);
        for (int i = 0; i < dx.Length; i++)
        {
            dx[i] = AtlasAxes(buffer.Frequencies[i]);
            dz[i] = AtlasAxes(buffer.Spatial[i]);
            dx[i].W = dz[i].Y;
        }
    }

    private void WriteDisplacementAndCurvature(Vector4[] height, Span<Vector4> samples)
    {
        const int Wrap = Resolution - 1;
        for (int z = 0; z < Resolution; z++)
        {
            int row = z * Resolution;
            int north = ((z - 1) & Wrap) * Resolution;
            int south = ((z + 1) & Wrap) * Resolution;
            for (int x = 0; x < Resolution; x++)
            {
                int i = row + x;
                Vector4 sample = AtlasAxes(height[i]);
                // The negative height Laplacian is positive on convex crests. Keep the sign across FFT interpolation.
                float neighbors = height[row + ((x - 1) & Wrap)].X + height[row + ((x + 1) & Wrap)].X
                    + height[north + x].X + height[south + x].X;
                sample.W = (4f * sample.Y - neighbors) * _inverseCellArea;
                samples[i] = sample;
            }
        }
    }

    private static void DuplicateFirstRows(Span<Vector4> samples)
    {
        // A duplicate row lets hardware filtering wrap within a cascade at both signs of world Z.
        for (int layer = 0; layer < LayersPerTile; layer++)
        {
            var tileLayer = samples.Slice(layer * LayerSamples, LayerSamples);
            tileLayer[..Resolution].CopyTo(tileLayer[(Resolution * Resolution)..]);
        }
    }

    private static Vector4 AtlasAxes(Vector4 value) => new(value.Y, value.X, value.Z, 0.0f);

    private void AddMode(Vector2 k, Vector2 peaks, Vector2 wind, Vector2I cell, RandomNumberGenerator rng)
    {
        var waveNumber = k.Length();
        var direction = k / waveNumber;
        var fairPower = RadialWeights(waveNumber * peaks.X / Mathf.Tau, _systems.Fair);
        var stormPower = RadialWeights(waveNumber * peaks.Y / Mathf.Tau, _systems.Squall);
        if (fairPower == Vector2.Zero && stormPower == Vector2.Zero) return;
        var fair = TravellingWeights(fairPower, direction, Bearings(wind, _systems.Fair), _systems.Fair);
        var squall = TravellingWeights(stormPower, direction, Bearings(wind, _systems.Squall), _systems.Squall);
        // A mode silent at the initial bearing can carry energy after a turn.
        var phaseSeed = new Vector4(rng.Randfn(), rng.Randfn(), rng.Randfn(), rng.Randfn());
        _windModes.Add(new WindMode(phaseSeed, fairPower, stormPower));
        _seeds.Add(phaseSeed * fair);
        _stormSeeds.Add(phaseSeed * squall);
        AddPropagation(direction, waveNumber, cell);
    }

    private void AddPropagation(Vector2 direction, float waveNumber, Vector2I cell, float? frequency = null)
    {
        _propagation.Add(new Vector3(direction.X, direction.Y, LoopFrequency(frequency ?? Mathf.Sqrt(Gravity * waveNumber))));
        _positive.Add(cell.Y * Resolution + Mathf.PosMod(cell.X, Resolution));
        _negative.Add(Mathf.PosMod(-cell.Y, Resolution) * Resolution + Mathf.PosMod(-cell.X, Resolution));
    }

    private float LoopFrequency(float frequency) => _repeatSeconds == 0f ? frequency :
        (float)(Math.Max(1d, Math.Round(frequency * (double)_repeatSeconds / Math.Tau)) * Math.Tau / _repeatSeconds);

    private static float RadialPower(float kRatio, Vector2 cutoffs)
    {
        var frequencyRatio = Mathf.Sqrt(kRatio);
        var width = frequencyRatio < 1.0f ? LowFrequencyWidth : HighFrequencyWidth;
        var peakDistance = (frequencyRatio - 1.0f) / width;
        var peak = Mathf.Pow(PeakEnhancement, Mathf.Exp(-0.5f * peakDistance * peakDistance));
        var tail = 1.0f - Mathf.SmoothStep(cutoffs.X, cutoffs.Y, kRatio);
        return Mathf.Exp(-1.25f / (kRatio * kRatio)) * peak * tail / Mathf.Pow(kRatio, 4.0f);
    }

    private Vector2 RadialWeights(float kRatio, SeaSystem system)
    {
        float ratio = system.CrossingLengthRatio;
        return new Vector2(RadialPower(kRatio, _wavenumberCutoff) * (1 - system.CrossingShare),
            RadialPower(kRatio * ratio, _wavenumberCutoff) * system.CrossingShare * ratio * ratio);
    }

    private static (Vector2 Main, Vector2 Crossing) Bearings(Vector2 wind, SeaSystem system) =>
        (wind.Rotated(system.PrimaryBearing), wind.Rotated(system.CrossingBearing));

    private static Vector4 TravellingWeights(Vector2 power, Vector2 direction, (Vector2 Main, Vector2 Crossing) axes, SeaSystem system)
    {
        float along = direction.Dot(axes.Main);
        float across = direction.Dot(axes.Crossing);
        float forward = Mathf.Sqrt(power.X * AngularPower(along, system.PrimarySpreadPower)
            + power.Y * AngularPower(across, system.CrossingSpreadPower));
        float reverse = Mathf.Sqrt(power.X * AngularPower(-along, system.PrimarySpreadPower)
            + power.Y * AngularPower(-across, system.CrossingSpreadPower));
        return new Vector4(forward, forward, reverse, reverse);
    }

    private static float AngularPower(float cosine, float spread) => Mathf.Pow(Mathf.Max(0.0f, cosine), spread);

    private static float SharedPower(List<Vector4> fair, List<Vector4> storm)
    {
        float crossPower = 0.0f;
        for (int i = 0; i < fair.Count; i++)
            crossPower += 2.0f * fair[i].Dot(storm[i]);
        float samples = Resolution * Resolution;
        return Mathf.Clamp(crossPower / (samples * samples), 0.0f, 1.0f);
    }

    private static void NormalizeVariance(List<Vector4> seeds) => NormalizeVariance(CollectionsMarshal.AsSpan(seeds));

    private static void NormalizeVariance(Span<Vector4> seeds)
    {
        var totalPower = 0.0f;
        foreach (var pair in seeds)
        {
            totalPower += 2.0f * pair.LengthSquared();
        }
        if (!(float.IsFinite(totalPower) && totalPower > 0.0f))
            throw new InvalidOperationException("The directional spectrum must contain energy.");
        // Parseval fixes the time-averaged spatial variance of each cascade at one square metre before weather gain.
        var scale = Resolution * Resolution / Mathf.Sqrt(totalPower);
        for (int index = 0; index < seeds.Length; index++)
        {
            seeds[index] *= scale;
        }
    }
}
