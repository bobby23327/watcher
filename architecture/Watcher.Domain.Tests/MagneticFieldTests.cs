using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Magnetic;

namespace Watcher.Domain.Tests;

[TestClass]
public sealed class MagneticFieldTests
{
    private const float Tick = 1f / 60f;

    [TestMethod]
    public void EarthBaselineHasZeroAnomalyAndPointsChartNorth()
    {
        var acc = MagneticFieldAccumulator.CreateEarthBaseline();
        var sample = acc.Resolve();
        Assert.AreEqual(MagneticSample.EarthNorth, sample.FieldVector);
        Assert.AreEqual(0f, sample.AnomalyIntensity);
        Assert.AreEqual(0f, sample.Turbulence);
        Assert.AreEqual(0f, sample.ElectromagneticInterference);
        Assert.AreEqual(MagneticAnomalyKind.None, sample.DominantKind);
        Assert.AreEqual(0f, sample.BearingRadians, 1e-5f);
        Assert.AreEqual(0f, sample.DipRadians, 1e-5f);
    }

    [TestMethod]
    public void PointAttractorPullsBearingAndVerticalDipAndRaisesAnomaly()
    {
        var acc = MagneticFieldAccumulator.CreateEarthBaseline();
        var source = new MagneticSourceSpec(
            MagneticSourceKind.PointAttractor,
            Position: new Vector3(12f, -10f, 0f),
            Strength: 3.5f,
            CoreRadius: 5f,
            OuterRadius: 40f,
            Turbulence: 0.15f,
            ElectromagneticStrength: 0.35f);

        acc.AddSource(Vector3.Zero, source, timeSeconds: 1.0);
        var sample = acc.Resolve();

        Assert.IsTrue(sample.FieldVector.X > 1.5f, "Strong east attractor pulls horizontal field east.");
        Assert.IsTrue(sample.FieldVector.Y < -1.0f, "Subsea attractor pulls magnetic dip downward.");
        Assert.IsTrue(sample.DipRadians < -0.35f);
        Assert.IsTrue(sample.AnomalyIntensity > 0.5f);
        Assert.IsTrue(sample.ElectromagneticInterference > 0.2f);
        Assert.AreEqual(MagneticAnomalyKind.VerticalDip, sample.DominantKind);
    }

    [TestMethod]
    public void AuroraSubstormAndDeadCalmInjectMildGlobalAnomalies()
    {
        var stormAcc = MagneticFieldAccumulator.CreateEarthBaseline();
        stormAcc.AddGlobalGeomagneticStorm(0.8f, timeSeconds: 4.5);
        var storm = stormAcc.Resolve();
        Assert.AreEqual(MagneticAnomalyKind.GeomagneticStorm, storm.DominantKind);
        Assert.IsTrue(storm.AnomalyIntensity > 0.1f);
        Assert.IsTrue(storm.Turbulence > 0.1f);

        var calmAcc = MagneticFieldAccumulator.CreateEarthBaseline();
        calmAcc.AddGlobalDeadCalm(timeSeconds: 3.0);
        var calm = calmAcc.Resolve();
        Assert.AreEqual(MagneticAnomalyKind.DeadCalm, calm.DominantKind);
        Assert.IsTrue(calm.AnomalyIntensity > 0.04f);
    }

    [TestMethod]
    public void NominalNeedleSettlesSmoothlyWithZeroMicroJitter()
    {
        var state = new CompassNeedleState();
        var nominal = MagneticSample.Nominal;
        // Facing East: dialRight is +Z (South), dialForward is +X (East), so North (-Z) sits at 9 o'clock (270 deg).
        var rightEast = new Vector3(0f, 0f, 1f);
        var fwdEast = new Vector3(1f, 0f, 0f);
        state.Step(nominal, rightEast, fwdEast, CompassNeedleProfile.HandheldDry, 0f);

        float expected = MathF.PI * 1.5f;
        for (int i = 0; i < 60; i++)
        {
            var output = state.Step(nominal, rightEast, fwdEast, CompassNeedleProfile.HandheldDry, Tick);
            Assert.AreEqual(expected, output.YawRadians, 1e-4f);
            Assert.AreEqual(0f, output.DipRadians, 1e-4f);
            Assert.AreEqual(0f, output.GlassContactImpulse);
        }
    }

    [TestMethod]
    public void TiltedDialOnChestHookPreservesHorizontalBearingWithoutForeshortening()
    {
        var state = new CompassNeedleState();
        var nominal = MagneticSample.Nominal;
        // Player facing East, compass pitched 72 deg back on chest hook: dialRight stays (0,0,1), dialForward points mostly up.
        var dialRight = new Vector3(0f, 0f, 1f);
        var dialForward = Vector3.Normalize(new Vector3(0.31f, 0.95f, 0f));
        var output = state.Step(nominal, dialRight, dialForward, CompassNeedleProfile.HandheldDry, 0f);
        Assert.AreEqual(MathF.PI * 1.5f, output.YawRadians, 1e-4f);
    }

    [TestMethod]
    public void EveryActiveAnomalyProducesIrregularHighFrequencyMicroJitter()
    {
        var acc = MagneticFieldAccumulator.CreateEarthBaseline();
        // Pure static attractor (zero explicit turbulence) still must trigger irregular high-frequency micro-jitter.
        acc.AddSource(Vector3.Zero, new MagneticSourceSpec(
            MagneticSourceKind.PointAttractor,
            Position: new Vector3(20f, 0f, -20f),
            Strength: 0.45f,
            CoreRadius: 5f,
            OuterRadius: 60f,
            Turbulence: 0f,
            ElectromagneticStrength: 0f), 0d);
        var sample = acc.Resolve();
        Assert.IsTrue(sample.AnomalyIntensity > 0.2f);

        var dry = new CompassNeedleState();
        var boat = new CompassNeedleState();
        dry.Step(sample, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.HandheldDry, 0f);
        boat.Step(sample, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.BoatLiquid, 0f);

        float dryMin = float.MaxValue, dryMax = float.MinValue;
        float boatMin = float.MaxValue, boatMax = float.MinValue;
        int drySignFlips = 0;
        float prevDryDelta = 0f;
        float prevDryYaw = dry.YawRadians;

        for (int i = 0; i < 120; i++)
        {
            var dOut = dry.Step(sample, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.HandheldDry, Tick);
            var bOut = boat.Step(sample, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.BoatLiquid, Tick);
            if (i < 40)
            {
                prevDryYaw = dOut.YawRadians;
                continue;
            }
            float stepDelta = dOut.YawRadians - prevDryYaw;
            if (stepDelta > MathF.PI) stepDelta -= MathF.Tau;
            else if (stepDelta < -MathF.PI) stepDelta += MathF.Tau;
            if (prevDryDelta != 0f && MathF.Sign(stepDelta) != MathF.Sign(prevDryDelta)) drySignFlips++;
            prevDryDelta = stepDelta;
            prevDryYaw = dOut.YawRadians;

            dryMin = MathF.Min(dryMin, dOut.YawRadians);
            dryMax = MathF.Max(dryMax, dOut.YawRadians);
            boatMin = MathF.Min(boatMin, bOut.YawRadians);
            boatMax = MathF.Max(boatMax, bOut.YawRadians);
        }

        float drySpread = dryMax - dryMin;
        float boatSpread = boatMax - boatMin;
        Assert.IsTrue(drySpread > 0.03f, $"Handheld needle must visibly jitter on anomaly (spread={drySpread}).");
        Assert.IsTrue(boatSpread > 0.01f, $"Boat liquid needle must still visibly tremble on anomaly (spread={boatSpread}).");
        Assert.IsTrue(drySpread > boatSpread, "Dry handheld needle must be more jitter-sensitive than oil-damped boat needle.");
        Assert.IsTrue(drySignFlips >= 12, $"Anomaly tremor must be high-frequency (flips={drySignFlips}).");
    }

    [TestMethod]
    public void SevereSubseaAttractorTriggersDipStopAndGlassContactImpulse()
    {
        var sample = new MagneticSample(new Vector3(0.2f, -3.5f, -0.3f), 0.7f, 0.85f, 0.95f,
            MagneticAnomalyKind.VerticalDip, 3.5f);
        var state = new CompassNeedleState();
        state.Step(MagneticSample.Nominal, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.HandheldDry, 0f);

        float maxImpact = 0f;
        float minDip = 0f;
        for (int i = 0; i < 90; i++)
        {
            var output = state.Step(sample, Vector3.UnitX, -Vector3.UnitZ, CompassNeedleProfile.HandheldDry, Tick);
            maxImpact = MathF.Max(maxImpact, output.GlassContactImpulse);
            minDip = MathF.Min(minDip, output.DipRadians);
        }

        Assert.IsTrue(minDip <= -CompassNeedleProfile.HandheldDry.MaxDipRadians + 0.01f);
        Assert.IsTrue(maxImpact > 0f, "Extreme dip slam must report a glass/dial contact impulse for audio.");
    }

    [TestMethod]
    public void GimbalCountersHeelAndReportsStopImpactOnce()
    {
        var gimbal = new CompassGimbalState();
        const float limit = CompassGimbalState.DefaultLimitRadians;
        gimbal.Step(new Vector3(0f, -9.8f, 0f), 0f, limit);
        int impacts = 0;
        for (int i = 0; i < 120; i++)
        {
            var reading = gimbal.Step(new Vector3(16f, -4f, 0f), Tick, limit);
            Assert.IsTrue(MathF.Abs(reading.RollRadians) <= limit);
            if (reading.StopImpactSpeed > 0f) impacts++;
        }
        Assert.AreEqual(1, impacts);
        Assert.AreEqual(limit, gimbal.RollRadians);
    }

    [TestMethod]
    public void BezelRotatesContinuouslyWithSpringyOvershootAndResetsCleanly()
    {
        var bezel = new CompassBezelState();
        bezel.Nudge(0.5f);
        float peak = 0f;
        for (int i = 0; i < 90; i++)
        {
            float angle = bezel.Step(Tick);
            peak = MathF.Max(peak, angle);
        }
        Assert.IsTrue(peak > 0.505f, "Under-damped spring bezel should exhibit subtle tactile overshoot.");
        Assert.AreEqual(0.5f, bezel.AngleRadians, 0.005f);

        bezel.Reset();
        Assert.AreEqual(0f, bezel.AngleRadians);
        Assert.AreEqual(0f, bezel.AngularSpeedRadiansPerSecond);
    }
}
