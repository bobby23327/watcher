using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class WaveRhythmTests
{
    [TestMethod]
    public void DefaultSettingsValidateAndInvalidRangesFailFast()
    {
        WaveRhythmSettings.Default.Validate();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WaveRhythmSettings.Default with { HeadClimbFullSlope = 0.05f }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WaveRhythmSettings.Default with { MaxSurfSpeedMetersPerSecond = 8f }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WaveRhythmSettings.Default with { MaxSafeRollDegrees = 60f }).Validate());
    }

    [TestMethod]
    public void HeadOnFullThrottlePenalizesMoreThanQuarteringCut()
    {
        var s = WaveRhythmSettings.Default;
        var headSolver = new WaveRhythmSolver();
        var cutSolver = new WaveRhythmSolver();
        WaveRhythmOutput headOut = default;
        WaveRhythmOutput cutOut = default;

        // Same slope magnitude (0.24): dead head-on vs ~38 deg oblique quartering cut.
        float mag = 0.24f;
        float cutAngle = 38f * (MathF.PI / 180f);
        for (int i = 0; i < 45; i++)
        {
            headOut = headSolver.Step(in s, new(1f / 60f, 10.5f, 1f, 1f, 0.7f, mag, 0f, 0f, 0f, 0f, 0f));
            cutOut = cutSolver.Step(in s, new(1f / 60f, 10.5f, 1f, 1f, 0.7f,
                mag * MathF.Cos(cutAngle), mag * MathF.Sin(cutAngle), 0f, 0f, 0f, 0f));
        }

        Assert.AreEqual(WaveRhythmPhase.HeadSlam, headOut.Phase);
        Assert.IsTrue(headOut.ForwardAccelerationMps2 < -0.8f, $"Expected head-on drag, got {headOut.ForwardAccelerationMps2}");
        Assert.IsTrue(cutOut.QuarteringCut01 > 0.5f, $"Expected oblique cut bonus, got {cutOut.QuarteringCut01}");
        Assert.IsTrue(cutOut.ForwardAccelerationMps2 > headOut.ForwardAccelerationMps2 + 0.8f,
            $"Quartering ({cutOut.ForwardAccelerationMps2}) should beat dead head-on ({headOut.ForwardAccelerationMps2}).");
        Assert.IsTrue(cutOut.DragReliefFraction > headOut.DragReliefFraction + 0.25f);
    }

    [TestMethod]
    public void DownWaveSurfingBuildsMomentumAndCoastsSmoothly()
    {
        var s = WaveRhythmSettings.Default;
        var solver = new WaveRhythmSolver();
        WaveRhythmOutput peak = default;

        for (int i = 0; i < 40; i++)
        {
            peak = solver.Step(in s, new(1f / 60f, 11.2f, 0.92f, 0.95f, 0f, -0.22f, 0.02f, 0f, 0.35f, 0f, 0f));
        }

        Assert.AreEqual(WaveRhythmPhase.Surfing, peak.Phase);
        Assert.IsTrue(peak.SurfMomentum01 > 0.7f);
        Assert.IsTrue(peak.ForwardAccelerationMps2 > 0.8f);
        Assert.IsTrue(peak.RecommendedFovOffsetDeg > 1.2f);

        // Passing into flat trough should preserve partial coasting surge rather than cutting off abruptly.
        var afterQuarterSecond = solver.Step(in s, new(0.25f, 13.5f, 0.9f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f));
        Assert.IsTrue(afterQuarterSecond.SurfMomentum01 > 0.45f,
            $"Expected smooth surf coasting momentum, got {afterQuarterSecond.SurfMomentum01}");

        // Exceeding MaxSurfSpeed caps additional boost cleanly.
        var atCap = solver.Step(in s, new(1f / 60f, s.MaxSurfSpeedMetersPerSecond + 0.2f, 1f, 1f, 0f, -0.25f, 0f, 0f, 0.5f, 0f, 0f));
        Assert.AreEqual(0f, atCap.ForwardAccelerationMps2, 1e-4f);
    }

    [TestMethod]
    public void BroadsideWaveAppliesRollTorqueCappedBySafeRollLimit()
    {
        var s = WaveRhythmSettings.Default;
        var solver = new WaveRhythmSolver();
        WaveRhythmOutput levelHit = default;
        for (int i = 0; i < 30; i++)
            levelHit = solver.Step(in s, new(1f / 60f, 8f, 0.7f, 1f, 0f, 0.01f, 0.28f, 0f, 0f, 0.85f, 0.95f));

        Assert.AreEqual(WaveRhythmPhase.BeamBroach, levelHit.Phase);
        Assert.IsTrue(levelHit.RollTorqueNormalized > 1.0f);
        Assert.IsTrue(MathF.Abs(levelHit.YawTorqueNormalized) > 0.35f);

        float overLimitRad = (s.MaxSafeRollDegrees + 1f) * (MathF.PI / 180f);
        var cappedHit = solver.Step(in s, new(1f / 60f, 8f, 0.7f, 1f, 0f, 0.01f, 0.28f, overLimitRad, 0f, 0.85f, 0.95f));
        Assert.AreEqual(0f, cappedHit.RollTorqueNormalized, 1e-4f);
    }

    [TestMethod]
    public void DisabledSettingsProduceZeroAdjustment()
    {
        var s = WaveRhythmSettings.Default with { Enabled = false };
        var solver = new WaveRhythmSolver();
        var output = solver.Step(in s, new(1f / 60f, 10f, 1f, 1f, 0.8f, -0.25f, 0.3f, 0f, 0.9f, 0.9f, 0.9f));
        Assert.AreEqual(default, output);
    }
}
