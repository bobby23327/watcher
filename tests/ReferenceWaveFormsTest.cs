using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

public partial class ReferenceWaveFormsTest : AsyncSceneTest
{
    private const int Side = FftSea.Side;
    private const float DomainMeters = 24f;
    private const float Sharpness = 1.1f;
    private const float Tolerance = 0.0001f;
    private readonly record struct Wave(Vector2I Mode, float Amplitude, float Phase = 0);
    private readonly StringBuilder _sections = new("shape,meters,height_m,slope_x,slope_z,orbit_x_m,orbit_z_m\n");
    private readonly FftSeaTransform _fft = new(Side);

    protected override Task RunTest()
    {
        Measure("sine", [new(new(2, 0), 0.25f)], 0.4f);
        Measure("two-directions", [new(new(2, 0), 0.25f), new(new(0, 3), 0.18f, 0.6f)], 0.4f);
        Measure("octaves", WaveTrain(false), 0.4f);
        Measure("golden-angle-orbits", WaveTrain(true), 0.4f);
        Measure("sharp-crest", SharpHarmonics(), 0f);
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 1) throw new ArgumentException("Pass at most one output CSV path.");
        if (args.Length == 1) File.WriteAllText(ProjectSettings.GlobalizePath(args[0]), _sections.ToString());
        Quit();
        return Task.CompletedTask;
    }

    private static Wave[] WaveTrain(bool goldenSpiral)
    {
        const int octaveCount = 4;
        using var rng = new RandomNumberGenerator { Seed = FftSea.ShortSeed };
        var waves = new Wave[octaveCount];
        for (int octave = 0; octave < waves.Length; octave++)
        {
            float angle = goldenSpiral ? octave * Mathf.Pi * (3f - Mathf.Sqrt(5f)) : rng.Randf() * Mathf.Tau;
            int frequency = 2 << octave;
            var mode = (Vector2I)(Vector2.FromAngle(angle) * frequency).Round();
            waves[octave] = new Wave(mode, 0.4f / frequency, rng.Randf() * Mathf.Tau);
        }
        return waves;
    }

    private static Wave[] SharpHarmonics()
    {
        const int harmonics = 7, steps = 128;
        var waves = new Wave[harmonics];
        for (int harmonic = 1; harmonic <= harmonics; harmonic++)
        {
            double sum = 0;
            for (int i = 0; i < steps; i++)
            {
                double phase = Math.Tau * i / steps;
                sum += Math.Exp(Sharpness * Math.Cos(phase)) * Math.Cos(harmonic * phase);
            }
            waves[harmonic - 1] = new(new(2 * harmonic, 0), (float)(2 * sum / steps));
        }
        return waves;
    }

    private void Measure(string name, Wave[] waves, float seconds)
    {
        var heights = new Vector4[Side * Side];
        var slopes = new Vector4[Side * Side];
        var orbits = new Vector4[Side * Side];
        foreach (var wave in waves) AddWave(wave, seconds, heights, slopes, orbits);
        heights = _fft.InversePair(heights);
        slopes = _fft.InversePair(slopes);
        orbits = _fft.InversePair(orbits);
        float error = 0f;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            int i = z * Side + x;
            var point = new Vector2(x, z) * (DomainMeters / Side);
            var sample = new Vector3(heights[i].X, slopes[i].X, slopes[i].Z);
            var orbit = new Vector2(orbits[i].X, orbits[i].Z);
            error = Mathf.Max(error, CheckNode(waves, seconds, point, sample, orbit));
            if (z == 0) AppendSection(name, point.X, sample, orbit);
        }
        if (error > Tolerance) throw new InvalidOperationException($"{name} exceeded its Fourier control tolerance: {error:G5}.");
        if (name == "sharp-crest") CheckSharpPeak(heights, slopes);
        GD.Print($"Wave control {name}: {waves.Length} modes, peak height/slope/orbit error {error:G4}.");
    }

    private static void AddWave(Wave wave, float seconds, Vector4[] heights, Vector4[] slopes, Vector4[] orbits)
    {
        var k = (Vector2)wave.Mode * (Mathf.Tau / DomainMeters);
        float phase = wave.Phase - Mathf.Sqrt(FftSeaSpectrum.Gravity * k.Length()) * seconds;
        var h = Vector2.FromAngle(phase) * (wave.Amplitude * Side * Side / 2);
        var ih = new Vector2(-h.Y, h.X);
        var dir = k.Normalized();
        WriteModes(heights, wave.Mode, h, Vector2.Zero);
        WriteModes(slopes, wave.Mode, ih * k.X, ih * k.Y);
        WriteModes(orbits, wave.Mode, ih * dir.X, ih * dir.Y);
    }

    private static void WriteModes(Vector4[] target, Vector2I mode, Vector2 first, Vector2 second)
    {
        int Index(Vector2I k) => Mathf.PosMod(k.Y, Side) * Side + Mathf.PosMod(k.X, Side);
        target[Index(mode)] += new Vector4(first.X, first.Y, second.X, second.Y);
        target[Index(-mode)] += new Vector4(first.X, -first.Y, second.X, -second.Y);
    }

    private static float CheckNode(Wave[] waves, float seconds, Vector2 point, Vector3 sample, Vector2 orbit)
    {
        var expected = Vector3.Zero;
        var horizontal = Vector2.Zero;
        foreach (var wave in waves)
        {
            var k = (Vector2)wave.Mode * (Mathf.Tau / DomainMeters);
            float phase = wave.Phase + k.Dot(point) - Mathf.Sqrt(FftSeaSpectrum.Gravity * k.Length()) * seconds;
            float sine = -wave.Amplitude * Mathf.Sin(phase);
            expected += new Vector3(wave.Amplitude * Mathf.Cos(phase), k.X * sine, k.Y * sine);
            horizontal += k.Normalized() * sine;
        }
        return Mathf.Max(sample.DistanceTo(expected), orbit.DistanceTo(horizontal));
    }

    private static void CheckSharpPeak(Vector4[] heights, Vector4[] slopes)
    {
        float k = 2f * Mathf.Tau / DomainMeters;
        float relief = heights[0].X - heights[Side / 4].X;
        if (Mathf.Abs(relief - (Mathf.Exp(Sharpness) - Mathf.Exp(-Sharpness))) > Tolerance)
            throw new InvalidOperationException("The harmonic crest lost the exponential peak-to-trough height.");
        for (int x = 0; x < Side; x++)
        {
            float phase = 2f * Mathf.Tau * x / Side;
            float slope = -Sharpness * k * Mathf.Sin(phase) * Mathf.Exp(Sharpness * Mathf.Cos(phase));
            if (Mathf.Abs(slopes[x].X - slope) > Tolerance)
                throw new InvalidOperationException("The harmonic crest slope differs from the exponential curve.");
        }
    }

    private void AppendSection(string name, float x, Vector3 sample, Vector2 orbit) => _sections.AppendLine(
        string.Create(CultureInfo.InvariantCulture, $"{name},{x:R},{sample.X:R},{sample.Y:R},{sample.Z:R},{orbit.X:R},{orbit.Y:R}"));
}
