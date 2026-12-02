using Godot;
using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class FftFourCascadeTest : AsyncSceneTest
{
    private const float SampleTime = 3.375f;
    private const double LongWaveClock = 1_048_576.375;
    private const float TimingTolerance = 0.000005f;
    private const string TimingParameter = "fft_snapshot_timing";
    private static readonly Vector2[] Points = [new(-71.2f, -4.4f), new(-0.03f, 0.07f), new(18.75f, 29.5f), new(820, -93)];
    private static readonly float[] GridSpans = [0f, 0.35f, 0.9f, 5f];

    protected override Task RunTest()
    {
        var combined = MakeSea(Vector4.One);
        var single = new FftSea[FftSea.CascadeCount];
        for (int band = 0; band < single.Length; band++)
        {
            var gains = Vector4.Zero;
            gains[band] = 1f;
            single[band] = MakeSea(gains);
        }
        CheckSum(combined, single);
        CheckEachBand(single);
        CheckAuthoredWeights(single);
        CheckOrbitAxes(combined);
        CheckLooping();
        CheckDetailWind(single[2], FftSea.DetailDomainM.X);
        CheckDetailWind(single[3], FftSea.DetailDomainM.Y);
        CheckLongClock(combined);
        foreach (var sea in single) sea.Free();
        combined.Free();
        GD.Print("Four independent FFT bands sum to the shared displacement and velocity, with periodic detail and grid filtering.");
        Quit();
        return Task.CompletedTask;
    }

    private FftSea MakeSea(Vector4 gains, float repeatSeconds = 0f, Vector2? orbit = null)
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        sea.ConfigureDetailSpectra(DetailSeaBandSettings.Chop, DetailSeaBandSettings.Ripple, repeatSeconds);
        sea.SetBandContributions(gains, orbit);
        sea.Setup(Vector2.Right);
        sea.UpdateField(SampleTime, Vector2.Zero, 1f);
        return sea;
    }

    private static void CheckSum(FftSea combined, FftSea[] single)
    {
        foreach (var point in Points)
        foreach (float span in GridSpans)
        {
            Vector3 displacement = Vector3.Zero, velocity = Vector3.Zero;
            foreach (var sea in single)
            {
                displacement += sea.SampleDisplacement(point, span);
                velocity += sea.SampleOrbitalVelocity(point, span);
            }
            Require(combined.SampleDisplacement(point, span).DistanceTo(displacement) < 0.00001f, "Isolated FFT displacements did not add up.");
            Require(combined.SampleOrbitalVelocity(point, span).DistanceTo(velocity) < 0.00002f, "Isolated FFT velocities did not add up.");
        }
        float variance = 0;
        foreach (var sea in single) variance += sea.RmsMeters.LengthSquared();
        Require(Mathf.Abs(combined.RmsMeters.LengthSquared() - variance) < 0.00001f, "Wind RMS omitted a cascade.");
    }

    private static void CheckEachBand(FftSea[] seas)
    {
        var domains = new Vector4(FftSea.DomainM.X, FftSea.DomainM.Y, FftSea.DetailDomainM.X, FftSea.DetailDomainM.Y);
        var peaks = new Vector4(seas[0].SwellPeakM, FftSea.PeakLengthM.Y, FftSea.DetailPeakLengthM.X, FftSea.DetailPeakLengthM.Y);
        for (int i = 0; i < seas.Length; i++)
        {
            var sea = seas[i];
            var bounds = sea.PublishedDisplacementBound();
            var shift = new Vector2(-domains[i], domains[i]);
            float heightPower = 0, velocityPower = 0;
            foreach (var p in Points)
            {
                var displacement = sea.SampleDisplacement(p, 0);
                heightPower += displacement.Y * displacement.Y;
                velocityPower += sea.SampleOrbitalVelocity(p, 0).LengthSquared();
                Require(displacement.DistanceTo(sea.SampleDisplacement(p + shift, 0)) < 0.0001f, "An isolated tile failed to wrap.");
                Require(sea.SampleDisplacement(p, peaks[i]) == Vector3.Zero, "A fully filtered cascade displaced the coarse grid.");
                Require(displacement.Y <= sea.PublishedCrestBound() + 0.00001f, "Published crest bound missed an active tile.");
                var magnitude = displacement.Abs();
                Require(magnitude.X <= bounds.X && magnitude.Y <= bounds.Y && magnitude.Z <= bounds.Z,
                    "A displaced point escaped the grid culling bounds.");
            }
            Require(heightPower > 0.00001f && velocityPower > 0.0001f, $"FFT band {i} is silent.");
            GD.Print($"FFT band {i} domain={domains[i]:F1}m peak={peaks[i]:F2}m target_rms={sea.RmsMeters.Length():F4}m sampled_h_rms={Mathf.Sqrt(heightPower / Points.Length):F4}m.");
        }
    }

    private void CheckLooping()
    {
        using var shader = TimingShader();
        using var material = new ShaderMaterial { Shader = shader };
        foreach (float period in new[] { 0.1f, 2.1f, 24.1f, 24f })
        {
            var sea = MakeSea(Vector4.One, period);
            try
            {
                foreach (double phase in new[] { 0d, 0.1375d, period - 0.021d })
                    CheckLoopPhase(sea, material, period, phase);
            }
            finally { sea.Free(); }
            GD.Print($"FFT period {period:F1}s matched displacement, velocity and interpolation across nearby and distant cycles.");
        }
    }

    private static void CheckLoopPhase(FftSea sea, ShaderMaterial material, double period, double phase)
    {
        sea.UpdateField(phase, Vector2.Zero, 1f);
        sea.BindTo(material);
        var start = material.GetShaderParameter(TimingParameter).AsVector2();
        var atlas = PublishedAtlasHash(sea);
        var displacement = Array.ConvertAll(Points, p => sea.SampleDisplacement(p, 0));
        var velocity = Array.ConvertAll(Points, p => sea.SampleOrbitalVelocity(p, 0));
        int distantCycle = (int)Math.Ceiling(LongWaveClock / period);
        foreach (int cycle in new[] { 1, 3, distantCycle })
        {
            double clock = phase + cycle * period;
            sea.AdvanceField(clock, (float)period, Vector2.Zero, FftSea.NominalStormScale, 0.009f);
            sea.BindTo(material);
            var timing = material.GetShaderParameter(TimingParameter).AsVector2();
            Require(atlas.AsSpan().SequenceEqual(PublishedAtlasHash(sea)), "Looped GPU snapshot texels changed at fixed forcing.");
            Require(timing.Y > 0f && timing.DistanceTo(start) < TimingTolerance,
                $"Period {period}s changed the published interpolation from {start} to {timing} at {clock}s.");
            CheckLoopEndpoints(sea, clock, timing, displacement, velocity);
        }
    }

    private static byte[] PublishedAtlasHash(FftSea sea)
    {
        if (RenderingServer.GetRenderingDevice() != null)
        {
            using var image = sea.PublishedAtlas.GetImage();
            return SHA256.HashData(image.GetData());
        }
        // The headless renderer accepts the upload but does not support texture readback.
        var field = typeof(FftSea).GetField("_uploadPixels", BindingFlags.Instance | BindingFlags.NonPublic);
        var upload = field?.GetValue(sea) as byte[] ?? throw new MissingFieldException(nameof(FftSea), "_uploadPixels");
        return SHA256.HashData(upload);
    }

    private static void CheckLoopEndpoints(FftSea sea, double clock, Vector2 timing, Vector3[] displacement, Vector3[] velocity)
    {
        for (int i = 0; i < Points.Length; i++)
        {
            Require(sea.SampleDisplacement(Points[i], 0).DistanceTo(displacement[i]) < 0.0001f, "Looped displacement changed.");
            Require(sea.SampleOrbitalVelocity(Points[i], 0).DistanceTo(velocity[i]) < 0.0002f, "Looped velocity changed.");
        }
        double start = clock - (double)timing.X * timing.Y;
        sea.UpdateField(start, Vector2.Zero, 1f);
        var lower = Array.ConvertAll(Points, p => sea.SampleDisplacement(p, 0));
        sea.UpdateField(start + timing.Y, Vector2.Zero, 1f);
        for (int i = 0; i < Points.Length; i++)
        {
            var upper = sea.SampleDisplacement(Points[i], 0);
            Require(lower[i].Lerp(upper, timing.X).DistanceTo(displacement[i]) < 0.0001f, "Shader endpoint interpolation diverged.");
            Require(((upper - lower[i]) / timing.Y).DistanceTo(velocity[i]) < 0.0003f,
                "The published orbital velocity used a different snapshot duration.");
        }
    }

    private static Shader TimingShader() => new() { Code = $"shader_type spatial; uniform vec2 {TimingParameter};" };

    private static void CheckLongClock(FftSea sea)
    {
        using var shader = TimingShader();
        using var material = new ShaderMaterial { Shader = shader };
        double interval = 1d / FftSea.SnapshotHz;
        sea.UpdateField(LongWaveClock, Vector2.Zero, 1f);
        sea.BindTo(material);
        var timing = material.GetShaderParameter(TimingParameter).AsVector2();
        Require(timing.DistanceTo(new(0.5f, (float)interval)) < TimingTolerance && timing.Y > 0f,
            $"Long clock snapshots must straddle the query with a positive interval, got {timing}.");
        var displacement = Array.ConvertAll(Points, p => sea.SampleDisplacement(p, 0));
        var velocity = Array.ConvertAll(Points, p => sea.SampleOrbitalVelocity(p, 0));
        ulong revision = sea.AtlasRevision;
        sea.UpdateField(LongWaveClock + interval / 4d, Vector2.Zero, 1f);
        Require(sea.AtlasRevision == revision && MathF.Abs(sea.PublishedTiming.X - 0.75f) < TimingTolerance,
            "A sub-snapshot step at a long clock must advance only the interpolation.");
        CheckLongClockMotion(sea, displacement, velocity, (float)(interval / 4d));
        GD.Print($"FFT long clock {LongWaveClock:F3}s has blend {timing.X:F3} and interval {timing.Y:F6}s.");
    }

    private static void CheckLongClockMotion(FftSea sea, Vector3[] displacement, Vector3[] velocity, float elapsed)
    {
        float travel = 0f;
        for (int i = 0; i < Points.Length; i++)
        {
            var actual = sea.SampleDisplacement(Points[i], 0) - displacement[i];
            Require(actual.DistanceTo(velocity[i] * elapsed) < 0.00001f, "Long-clock displacement and velocity disagree.");
            travel += actual.LengthSquared();
        }
        Require(travel > 0.000001f, "Long-clock motion was quantized away.");
    }

    private void CheckOrbitAxes(FftSea reference)
    {
        var axis = new Vector2(0f, 0.65f);
        var sea = MakeSea(Vector4.One, orbit: axis);
        var gains = new Vector3(axis.X, 1f, axis.Y);
        Require(sea.PublishedDisplacementBound().DistanceTo(reference.PublishedDisplacementBound() * gains) < 0.00001f,
            "The displacement bounds did not follow the authored orbit axes.");
        foreach (var p in Points)
        {
            Require(sea.SampleDisplacement(p, 0).DistanceTo(reference.SampleDisplacement(p, 0) * gains) < 0.00001f,
                "Per-axis choppiness moved the waterline or the wrong orbit axis.");
            Require(sea.SampleOrbitalVelocity(p, 0).DistanceTo(reference.SampleOrbitalVelocity(p, 0) * gains) < 0.00002f,
                "Orbital velocity did not follow the authored horizontal axes.");
        }
        sea.Free();
    }

    private void CheckAuthoredWeights(FftSea[] single)
    {
        var gains = new Vector4(0.45f, 0f, 1.65f, 0.35f);
        var sea = MakeSea(gains);
        using var shader = new Shader { Code = "shader_type spatial; uniform vec4 fft_band_contributions = vec4(1.0); uniform vec2 fft_sea_gains;" };
        using var material = new ShaderMaterial { Shader = shader };
        sea.BindTo(material);
        Require(material.GetShaderParameter("fft_band_contributions").AsVector4() == gains,
            "The optical material did not receive the authored four-band contributions.");
        Require(material.GetShaderParameter("fft_sea_gains").AsVector2() == FftSea.FairRmsM,
            "Authored contributions were folded back into the weather gains.");
        foreach (var point in Points)
        {
            var expected = Vector3.Zero;
            for (int band = 0; band < single.Length; band++)
                expected += single[band].SampleDisplacement(point, 0f) * gains[band];
            Require(sea.SampleDisplacement(point, 0f).DistanceTo(expected) < 0.00001f,
                "The combined displacement must contain each authored contribution once.");
        }
        sea.Free();
    }

    private static void CheckDetailWind(FftSea sea, float domain)
    {
        float speed = AirConditions.GaleSpeed;
        sea.SetAirVelocity(Vector2.Right * speed);
        sea.AdvanceField(30f, 30f - SampleTime, Vector2.Right, FftSea.NominalStormScale, 0.009f);
        var east = PropagationDirection(sea, domain);
        var before = sea.SampleDisplacement(Points[0], 0);
        sea.SetAirVelocity(Vector2.Left * speed);
        sea.AdvanceField(30f, 0f, Vector2.Right, FftSea.NominalStormScale, 0.009f);
        Require(before == sea.SampleDisplacement(Points[0], 0), "Changing wind at a frozen time moved a detail crest.");
        sea.AdvanceField(96f, 66f, Vector2.Right, FftSea.NominalStormScale, 0.009f);
        var west = PropagationDirection(sea, domain);
        Require(east.X > 0.7f && west.X < -0.7f, $"A detail sea failed to turn with the wind: {east} -> {west}.");
        float gustRms = sea.RmsMeters.Y;
        sea.SetAirVelocity(Vector2.Zero);
        sea.AdvanceField(108f, 12f, Vector2.Zero, FftSea.NominalStormScale, 0.009f);
        float remainingPower = Mathf.Pow(sea.RmsMeters.Y / gustRms, 2);
        Require(Mathf.Abs(remainingPower - Mathf.Exp(-1f)) < 0.0001f, "A detail sea failed to decay in still air.");
        GD.Print($"Detail sea {domain} m east / west flux {east} / {west}, residual power after 12 s {remainingPower:F4}.");
    }

    private static Vector2 PropagationDirection(FftSea sea, float domain)
    {
        const int probes = 32;
        float halfTexel = 0.5f * domain / FftSea.Side;
        var east = new Vector2(halfTexel, 0f);
        var south = new Vector2(0f, halfTexel);
        var flux = Vector2.Zero;
        for (int z = 0; z < probes; z++)
        for (int x = 0; x < probes; x++)
        {
            var point = new Vector2(x, z) * (domain / probes);
            float dx = sea.SampleDisplacement(point + east, 0).Y - sea.SampleDisplacement(point - east, 0).Y;
            float dz = sea.SampleDisplacement(point + south, 0).Y - sea.SampleDisplacement(point - south, 0).Y;
            flux -= new Vector2(dx, dz) * sea.SampleOrbitalVelocity(point, 0).Y;
        }
        return flux.Normalized();
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
