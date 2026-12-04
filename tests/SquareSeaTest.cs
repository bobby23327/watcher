using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class SquareSeaTest : AsyncSceneTest
{
    private const float SwellOnlySpan = 5f;
    private static readonly Vector2 Offshore = new(-90, -85);
    private static readonly Vector2 Lee = new(4, -31);
    private static readonly Vector2 Headland = new(56, -38);

    protected override Task RunTest()
    {
        CheckOpenWaterPreview();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--offshore-only") >= 0)
        {
            Quit();
            return Task.CompletedTask;
        }
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        sea.Survey = CoastTestSurvey.SouthBayStation();
        Root.AddChild(sea);
        sea.SetProcess(false);
        sea.SetOffshoreRise(0);
        var fft = sea.GetNode<FftSea>("FFTSea");
        sea._Process(1);
        double ordinary = QueryCost(sea);
        sea.SetSquareSeaPreview(true);
        sea._Process(4);
        CheckDirections(fft);
        CheckProbes(sea, fft);
        double square = QueryCost(sea);
        GD.Print($"Public height query, ordinary / square {ordinary:F3} / {square:F3} us ({square / ordinary:F2}x).");
        CheckPlayback(sea, fft);
        sea.Free();
        Quit();
        return Task.CompletedTask;
    }

    private void CheckOpenWaterPreview()
    {
        var point = new Vector2(6144f, -5632f);
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        var observer = new Camera3D { Position = new(point.X, 3f, point.Y) };
        Root.AddChild(sea);
        Root.AddChild(observer);
        observer.MakeCurrent();
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea._Process(0);
        sea.SetSquareSeaPreview(true);
        sea._Process(4);

        var fft = sea.GetNode<FftSea>("FFTSea");
        CheckDirections(fft);
        if (fft.CrossingShelter != null)
            throw new InvalidOperationException("Offshore square sea created a coastal shelter field.");
        var drift = sea.SampleVoyageDrift(point);
        if (!float.IsFinite(drift.Height) || !drift.Velocity.IsFinite() || drift.Height != sea.SampleVoyageHeight(point))
            throw new InvalidOperationException("Offshore square sea returned an invalid water sample.");
        CheckOpenWaterOrbit(fft, point);
        CheckShelterRetirement(sea, fft, observer);
        GD.Print($"Offshore square sea at {point}: height {drift.Height:F3} m, drift {drift.Velocity}.");
        observer.Free();
        sea.Free();
    }

    private static void CheckOpenWaterOrbit(FftSea fft, Vector2 point)
    {
        var orbit = fft.SampleDisplacement(point, SwellOnlySpan);
        var horizontal = new Vector2(orbit.X, orbit.Z);
        var mode = fft.CrossSeaPreview;
        CheckComponent(point, mode.Primary, mode.Heading, 1f, horizontal);
        CheckComponent(point, mode.Crossing, mode.CrossingHeading, 1f, horizontal);
    }

    private static void CheckShelterRetirement(Ocean sea, FftSea fft, Camera3D observer)
    {
        var offshore = observer.Position;
        observer.Position = Vector3.Up * offshore.Y;
        sea._Process(0);
        if (fft.CrossingShelter == null)
            throw new InvalidOperationException("Returning to the coast did not initialize crossing shelter.");
        observer.Position = offshore;
        sea._Process(0);
        sea.SetSquareSeaPreview(false);
        sea._Process(4);
        if (fft.CrossSeaPreview.Blend != 0f || fft.CrossingShelter != null)
            throw new InvalidOperationException("An offshore preview ended without retiring its coastal crossing shelter.");
    }

    private static void CheckDirections(FftSea fft)
    {
        var preview = fft.CrossSeaPreview;
        var a = new Vector2(preview.Primary.X, preview.Primary.Y);
        var b = new Vector2(preview.Crossing.X, preview.Crossing.Y);
        if (preview.Blend != 1 || Math.Abs(a.Normalized().Dot(b.Normalized())) > 0.001f ||
            !Mathf.IsEqualApprox(Mathf.Tau / a.Length(), 64) || !Mathf.IsEqualApprox(Mathf.Tau / b.Length(), 52))
            throw new InvalidOperationException($"Unexpected cross-sea wavevectors {a} and {b}.");
        float ratio = Mathf.Pow(preview.Crossing.W / preview.Primary.W, 2);
        if (ratio < 0.75f || ratio > 1) throw new InvalidOperationException($"Unexpected crossing energy {ratio}.");
    }

    internal static readonly Vector2[] ProbePositions = [Offshore, Lee, Headland];

    private static void CheckProbes(Ocean sea, FftSea fft)
    {
        foreach (var p in ProbePositions)
        {
            float primary = sea.SwellTransmissionAt(p);
            float crossing = fft.CrossingShelter.TransmissionAt(p);
            GD.Print($"Transmission at {p}: {primary:F3} / {crossing:F3}.");
            if (crossing < 0.9f || (p == Lee ? primary > 0.35f : primary < 0.9f))
                throw new InvalidOperationException($"Unexpected directional shelter at {p}.");
        }
        for (int step = 0; step < 12; step++)
        {
            sea._Process(0.25);
            foreach (var p in ProbePositions)
            {
                var preview = fft.CrossSeaPreview;
                var orbit = fft.SampleDisplacement(p, SwellOnlySpan);
                var horizontal = new Vector2(orbit.X, orbit.Z);
                CheckComponent(p, preview.Primary, preview.Heading, sea.SwellTransmissionAt(p), horizontal);
                CheckComponent(p, preview.Crossing, preview.CrossingHeading, fft.CrossingShelter.TransmissionAt(p), horizontal);
            }
        }
    }

    private static void CheckComponent(Vector2 p, Vector4 mode, Vector2 heading, float transmission, Vector2 orbit)
    {
        float phase = new Vector2(mode.X, mode.Y).Dot(p) + mode.Z;
        float expected = -mode.W * Mathf.Sin(phase) * transmission;
        if (Mathf.Abs(orbit.Dot(heading) - expected) > 0.001f)
            throw new InvalidOperationException($"Incorrect orbital projection at {p} along {heading}.");
    }

    private static double QueryCost(Ocean sea)
    {
        const int Samples = 4096;
        double[] times = new double[7];
        for (int run = -1; run < times.Length; run++)
        {
            long start = Stopwatch.GetTimestamp();
            float sum = 0;
            for (int i = 0; i < Samples; i++)
                sum += sea.SampleHeight(new Vector2(i % 64 * 2 - 63, i / 64 * 2 - 63));
            if (!float.IsFinite(sum)) throw new InvalidOperationException("Non-finite waterline.");
            if (run >= 0) times[run] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / Samples;
        }
        Array.Sort(times);
        return times[times.Length / 2];
    }

    private static void CheckPlayback(Ocean sea, FftSea fft)
    {
        var frozen = sea.SampleDrift(Offshore);
        sea.EnvironmentRate = 0;
        sea._Process(1);
        if (sea.SampleDrift(Offshore) != frozen) throw new InvalidOperationException("Paused square sea moved.");
        sea.EnvironmentRate = 20;
        sea._Process(0.25);
        if (sea.SampleDrift(Offshore) == frozen) throw new InvalidOperationException("Square sea failed to resume.");
        sea.SetSeaState(Vector2.Down);
        sea._Process(0.3);
        if (fft.CrossSeaPreview.Primary.W != 0 || fft.CrossSeaPreview.Crossing.W != 0)
            throw new InvalidOperationException("Dead calm retained a crossed swell.");
        sea.SetSquareSeaPreview(false);
        sea._Process(0.3);
        if (fft.CrossSeaPreview.Blend != 0 || fft.CrossingShelter != null)
            throw new InvalidOperationException("Ended preview kept a directional field.");
    }
}
