using Godot;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class OceanHillMathTest : AsyncSceneTest
{
    private const float ReliefClockSeconds = 32f;

    protected override Task RunTest()
    {
        using var config = GD.Load<OceanHillConfig>(OceanHillSystem.DefaultConfigPath).Duplicate() as OceanHillConfig
            ?? throw new InvalidOperationException("The production ocean hill profile could not be instantiated.");
        var sea = new OceanHillSystem(config);
        Assert(Marshal.SizeOf<OceanHillEntity>() == 48, "Unexpected hill SSBO layout.");
        CheckHeightMultiplier(CheckRelief(sea), config);
        CheckWeatherResponse();
        CheckSampling(sea);
        CheckEvents(sea, config);
        CheckRateChanges(config);
        CheckLimits(config);
        CheckTrainTargets(sea);
        Quit();
        return Task.CompletedTask;
    }

    private static (float Low, float High) CheckRelief(OceanHillSystem sea)
    {
        sea.Update(ReliefClockSeconds);
        var snapshot = sea.Previous;
        int[] counts = new int[4];
        foreach (var hill in snapshot.Entities) counts[(int)hill.Archetype]++;
        Assert(Array.TrueForAll(counts, n => n > 0), "Each weather archetype must occur.");
        float low = 0f, high = 0f, steep = 0f;
        double volume = 0f;
        for (int z = 0; z < OceanHillSystem.DomainMeters; z += 4)
        for (int x = 0; x < OceanHillSystem.DomainMeters; x += 4)
        {
            var p = snapshot.SampleAnalyticBase(new(x, z));
            low = Mathf.Min(low, p.X);
            high = Mathf.Max(high, p.X);
            steep = Mathf.Max(steep, new Vector2(p.Y, p.Z).Length());
            volume += p.X;
        }
        float mean = (float)(volume / (512 * 512));
        GD.Print($"Full hill field at {ReliefClockSeconds:F0} s: {low:F3}..{high:F3} m, mean {mean:F6} m, max slope {Angle(steep):F3}°, archetypes {string.Join('/', counts)}.");
        Assert(low < -4f && high >= 8f && Mathf.Abs(mean) < 0.001f, "Insufficient offshore relief or unbalanced mean.");
        Assert(steep <= Mathf.Tan(Mathf.DegToRad(24f)) + 0.0001f && sea.MaximumAbsoluteHeight >= Mathf.Max(-low, high),
            "Storm relief exceeded its slope or culling bound.");
        return (low, high);
    }

    private static void CheckHeightMultiplier((float Low, float High) amplified, OceanHillConfig config)
    {
        using var referenceConfig = (OceanHillConfig)config.Duplicate();
        referenceConfig.HeightScale = 1f;
        var reference = CheckRelief(new OceanHillSystem(referenceConfig));
        GD.Print($"Offshore relief at 1× and {config.HeightScale:F2}×: crest {reference.High:F3} to {amplified.High:F3} m; "
            + $"trough {reference.Low:F3} to {amplified.Low:F3} m.");
        Assert(amplified.High > reference.High && amplified.Low < reference.Low, "The authored multiplier did not increase both sides of the relief.");
    }

    private static void CheckSampling(OceanHillSystem sea)
    {
        var snap = sea.Previous;
        float analyticError = 0, gradientError = 0, wrapError = 0;
        var rng = new Random(52);
        for (int i = 0; i < 10000; i++)
        {
            var point = new Vector2(rng.NextSingle(), rng.NextSingle()) * OceanHillSystem.DomainMeters;
            var s = snap.SampleAnalyticBase(point);
            const float d = 0.25f;
            float dx = snap.SampleAnalyticBase(point + Vector2.Right * d).X - snap.SampleAnalyticBase(point - Vector2.Right * d).X;
            float dz = snap.SampleAnalyticBase(point + Vector2.Down * d).X - snap.SampleAnalyticBase(point - Vector2.Down * d).X;
            gradientError = Mathf.Max(gradientError, new Vector2(s.Y - dx / (2 * d), s.Z - dz / (2 * d)).Length());
            var sample = snap.SampleBase(point);
            analyticError = Mathf.Max(analyticError, Mathf.Abs(s.X - sample.X));
            // Keep the same representable chart fraction on both tiles so the check measures the field seam.
            const float ChartFractionsPerMeter = 256f;
            var periodic = (point * ChartFractionsPerMeter).Round() / ChartFractionsPerMeter;
            wrapError = Mathf.Max(wrapError, (snap.SampleBase(periodic) - snap.SampleBase(periodic + new Vector2(2048, -4096))).Length());
        }
        GD.Print($"4 m reconstruction max {analyticError:F5} m, analytic gradient max error {gradientError:F6}, periodic error {wrapError:F6}.");
        Assert(analyticError < 0.12f && gradientError < 0.0015f && wrapError < 0.0002f, "Hill sampling lost its source surface.");
        var previous = sea.Previous;
        sea.Update(32.045f);
        Assert(ReferenceEquals(previous, sea.Previous) && sea.Blend is > 0f and < 1f, "Frozen snapshot was replaced.");
        var forecast = sea.Next;
        sea.Update(32.10f);
        Assert(ReferenceEquals(forecast, sea.Previous), "Published forecast was not retained as the next interval start.");
    }

    private static void CheckEvents(OceanHillSystem sea, OceanHillConfig config)
    {
        var baseline = new OceanHillSystem(config);
        const float time = 40f, sampled = 49.25f;
        var p = new Vector2(2965, 430);
        sea.InjectTemporary(p, OceanHillArchetype.Plateau, time, 32f);
        Assert((sea.SampleMacroHeightAndGradient(p) - baseline.SampleAt(p, time)).Length() < 0.00001f, "Event birth popped.");
        sea.Update(sampled);
        baseline.Update(sampled);
        var e = sea.CaptureEvents(sampled);
        Assert(e.Length == 1, "Active event descriptor lost.");
        var local = sea.SampleMacroHeightAndGradient(p);
        var far = p + Vector2.Right * OceanHillSystem.DomainMeters;
        float response = local.X - baseline.SampleMacroHeightAndGradient(p).X;
        Assert(response > 2f && (sea.SampleMacroHeightAndGradient(far) - baseline.SampleMacroHeightAndGradient(far)).Length() < 0.00001f,
            $"Local hill response {response} m or duplicate event on a different chart tile.");
        var restored = new OceanHillSystem(config);
        restored.RestoreEvents(e, sampled);
        Assert(restored.SampleMacroHeightAndGradient(p) == local, "Local hill changed while restoring a voyage.");
        sea.Update(72.1f);
        Assert(sea.CaptureEvents(72.1f).Length == 0 && sea.SampleMacroHeightAndGradient(p) == baseline.SampleAt(p, 72.1f),
            "Expired event altered the sea field.");
        GD.Print($"Absolute-chart event amplitude {response:F3} m at {p}, no copy 2048 m east; restoration matched exactly.");
    }

    private static void CheckRateChanges(OceanHillConfig config)
    {
        using var tuned = (OceanHillConfig)config.Duplicate();
        var sea = new OceanHillSystem(tuned);
        var p = new Vector2(18f, 848f);
        sea.Update(32f);
        var before = sea.SampleMacroHeightAndGradient(p);
        tuned.DriftSpeedScale = 0.4f;
        tuned.BreathSpeedScale = 0.5f;
        sea.Reconfigure(tuned, 32f);
        Assert((before - sea.SampleMacroHeightAndGradient(p)).Length() < 0.00001f, "Rate retuning moved the frozen surface.");
        sea.Update(36.375f);
        var copy = new OceanHillSystem(tuned);
        copy.RestorePhase(sea.CapturePhase(36.375f), 36.375f);
        Assert(copy.SampleMacroHeightAndGradient(p) == sea.SampleMacroHeightAndGradient(p), "Integrated phases failed to restore.");
    }

    private static void CheckLimits(OceanHillConfig defaults)
    {
        using var extreme = (OceanHillConfig)defaults.Duplicate();
        extreme.HillCount = OceanHillConfig.MaxHills;
        extreme.DomainWarpStrength = 20f;
        extreme.HeightScale = extreme.ValleyDepthScale = 2f;
        extreme.RadiusScale = 0.65f;
        extreme.MaximumSlopeLimitDegrees = 18f;
        var sea = new OceanHillSystem(extreme);
        float maximum = 0;
        foreach (float t in new[] { 0f, 37.25f, 231.0f, 2782.0f })
        {
            sea.Update(t);
            foreach (var hill in sea.Previous.Entities)
                Assert(2f / Mathf.Max(hill.Data0.Z, hill.Data0.W) >= 76f - 0.0001f,
                    "A load-bearing hill narrowed to less than ten hull lengths.");
            for (int z = 0; z < 2048; z += 8)
            for (int x = 0; x < 2048; x += 8)
            {
                var v = sea.Previous.SampleAnalyticBase(new(x, z));
                maximum = Mathf.Max(maximum, new Vector2(v.Y, v.Z).Length());
            }
        }
        GD.Print($"64 hills at maximum height and warp, minimum radii, 18° limit: observed maximum {Angle(maximum):F3}°.");
        Assert(Angle(maximum) <= 18.001f, "Overlapping or warped hills exceeded the configured gradient limit.");
    }

    private static float Angle(float slope) => Mathf.RadToDeg(Mathf.Atan(slope));
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
