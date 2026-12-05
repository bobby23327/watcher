using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class SquallFrontTests
{
    [TestMethod]
    public void OffshoreFrontFormsInPlaceBeforeItsFootprintGainsShadowAndOutflow()
    {
        var air = new AirReading(new WindReading(10, 4), 0);
        var wall = SquallFront.Approaching(0, 0, 270, 8000, 8, 47);
        Assert.AreEqual(90d, wall.FormationSeconds);
        Assert.AreEqual(0f, wall.Strength);
        Assert.AreEqual(0f, wall.CoverAt(-10_000, 0));
        Assert.AreEqual(air, wall.SampleAir(air, -10_000, 0));
        Assert.IsFalse(wall.WindCanReach(-10_000, 0, 0));
        wall.Advance(22.5);
        Assert.AreEqual(0.15625f, wall.CoverAt(-10_000, 0));
        wall.Advance(22.5);
        Assert.AreEqual(0.5f, wall.Strength);
        var resumed = new SquallFront(wall.FromDegrees, wall.InitialPlaneMetres, 8, wall.Seed, wall.AgeSeconds, wall.FormationSeconds);
        Assert.AreEqual(wall.Strength, resumed.Strength);
        Assert.AreEqual(wall.SampleAir(air, -10_000, 0), resumed.SampleAir(air, -10_000, 0));
        resumed.Advance(45);
        Assert.AreEqual(1f, resumed.Strength);
        Assert.AreEqual(-7280d, resumed.DepthMetres(0, 0), 1e-8);
        Assert.AreEqual(0f, resumed.CoverAt(-5000, 0));
    }

    [TestMethod]
    public void NearbyApproachFormsEarlyAndAStartInsideOrLegacySnapshotIsMature()
    {
        var near = SquallFront.Approaching(0, 0, 270, 120, 8, 3);
        near.Advance(3.75);
        Assert.AreEqual(1f, near.Strength);
        Assert.AreEqual(-90d, near.DepthMetres(0, 0), 1e-8);
        Assert.AreEqual(1f, SquallFront.Approaching(0, 0, 270, 0, 8, 3).Strength);
        Assert.AreEqual(1f, SquallFront.Approaching(0, 0, 270, -1000, 8, 3).Strength);
        Assert.AreEqual(1f, new SquallFront(270, -2200, 8, 3, ageSeconds: 2).Strength);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new SquallFront(270, 0, 8, 3, formationSeconds: double.NaN));
    }

    [TestMethod]
    public void ADirectedOffshoreFrontCanStartAtFullStrength()
    {
        const double east = 8321d, south = -309d;
        var wall = SquallFront.Approaching(east, south, 217, 15_000, 8, 47, mature: true);

        Assert.AreEqual(0d, wall.FormationSeconds);
        Assert.AreEqual(1f, wall.Strength);
        Assert.AreEqual(-15_000d, wall.DepthMetres(east, south), 1e-8);
        Assert.AreEqual(1f, wall.CoverAt(east - 17_000d * wall.East, south - 17_000d * wall.South));
    }

    [TestMethod]
    public void AdjustingApproachCapsTheDistanceAndPreservesTheFrontPhases()
    {
        const double east = 8321d, south = -309d;
        var wall = SquallFront.Approaching(east, south, 217, 15_000, 8, 47);
        wall.Advance(30.25d);
        var adjusted = wall.WithAdjustedApproach(east, south, 3000, 12);

        Assert.AreEqual(wall.FromDegrees, adjusted.FromDegrees);
        Assert.AreEqual(wall.Seed, adjusted.Seed);
        Assert.AreEqual(wall.Phase, adjusted.Phase);
        Assert.AreEqual(wall.AnimationSeconds, adjusted.AnimationSeconds);
        Assert.AreEqual(wall.Strength, adjusted.Strength);
        Assert.AreEqual(wall.FormationSeconds, adjusted.FormationSeconds);
        Assert.AreEqual(12f, adjusted.SpeedMetresPerSecond);
        Assert.AreEqual(-3000d, adjusted.DepthMetres(east, south), 1e-8);
        Assert.AreEqual(wall.DepthMetres(750d, 400d) - wall.DepthMetres(east, south),
            adjusted.DepthMetres(750d, 400d) - adjusted.DepthMetres(east, south), 1e-8);

        adjusted.Advance(250d);
        Assert.AreEqual(0d, adjusted.DepthMetres(east, south), 1e-8);
        Assert.AreEqual(280.25f, adjusted.AnimationSeconds);
        Assert.AreEqual(1f, adjusted.Strength);
    }

    [DataTestMethod]
    [DataRow(120f, 2f)]
    [DataRow(-120f, 14.1f)]
    public void ChangingSpeedDoesNotRecedeFromANearbyOrCoveredAnchor(float remainingMetres, float newSpeed)
    {
        var wall = SquallFront.Approaching(0, 0, 217, 4016f + remainingMetres, 8, 47, mature: true);
        wall.Advance(502d);
        var adjusted = wall.WithAdjustedApproach(0, 0, 150, newSpeed);

        Assert.AreEqual(wall.DepthMetres(0, 0), adjusted.DepthMetres(0, 0), 1e-8);
        Assert.IsTrue(adjusted.PlaneMetres >= wall.PlaneMetres);
        Assert.AreEqual(wall.AgeSeconds, adjusted.AgeSeconds);
        Assert.AreEqual(wall.AnimationSeconds, adjusted.AnimationSeconds);
        adjusted.Advance(10d);
        Assert.AreEqual(-remainingMetres + 10d * newSpeed, adjusted.DepthMetres(0, 0), 1e-8);
    }

    [TestMethod]
    public void APassingBandModulatesRainAndWindInThePersistentInterior()
    {
        var wall = SquallFront.Approaching(0, 0, 270, -3500, 8, 73);
        var baseline = new AirReading(new WindReading(10, 4), 0);
        float weakest = float.MaxValue, strongest = 0f, driest = float.MaxValue, wettest = 0f;
        for (int second = 0; second < 40; second++)
        {
            var sample = wall.SampleAir(baseline, -100, 80);
            (weakest, strongest) = (Math.Min(weakest, sample.Wind.Speed), Math.Max(strongest, sample.Wind.Speed));
            (driest, wettest) = (Math.Min(driest, sample.RainRate), Math.Max(wettest, sample.RainRate));
            Assert.AreEqual(270f, sample.Wind.FromDegrees);
            Assert.IsTrue(sample.Wind.Speed < WindReading.MaximumSpeed && sample.RainRate <= 70f);
            wall.Advance(1d);
        }
        Assert.IsTrue(strongest - weakest > 10f && wettest - driest > 30f);
        wall.Advance(SquallFront.AnimationPeriodSeconds - 40 - 0.001);
        var before = wall.SampleAir(baseline, -100, 80);
        wall.Advance(0.002);
        var after = wall.SampleAir(baseline, -100, 80);
        Assert.AreEqual(before.Wind.Speed, after.Wind.Speed, 0.01f);
        Assert.AreEqual(before.RainRate, after.RainRate, 0.02f);
        Assert.AreEqual(1f, wall.Strength);
    }

    [TestMethod]
    public void CurvedLipReachesItsAnchorOnTimeAndHasNoTrailingEdge()
    {
        var wall = SquallFront.Approaching(8321, -309, 270, 6000, 8, 47);
        Assert.AreEqual(-6000d, wall.DepthMetres(8321, -309), 1e-8);
        wall.Advance(750);
        Assert.AreEqual(0d, wall.DepthMetres(8321, -309), 1e-8);
        wall.Advance(2 * SquallFront.AnimationPeriodSeconds);
        Assert.AreEqual(750f, wall.AnimationSeconds);
        foreach (double along in new[] { -832_000d, 0d, 1_356_000d })
            Assert.AreEqual(1f, SquallFront.Cover(wall.DepthMetres(8321, along)));
    }

    [TestMethod]
    public void ColdOutflowArrivesBeforeRainAndKeepsStrongerExistingRain()
    {
        var wall = SquallFront.Approaching(0, 0, 270, 0, 8, 40352);
        var air = new AirReading(new WindReading(10, 4), 0);
        Assert.AreEqual(air, wall.SampleAir(air, 1200, 0));
        var gust = wall.SampleAir(air, 70, 0);
        Assert.IsTrue(gust.Wind.Speed > air.Wind.Speed);
        Assert.AreEqual(0f, gust.RainRate);
        var rain = wall.SampleAir(air, -1600, 0);
        Assert.IsTrue(rain.RainRate > 30f);
        Assert.AreEqual(88f, wall.SampleAir(new(air.Wind, 88), -1600, 0).RainRate);
    }

    [TestMethod]
    public void RainStartsFiftyMetresAheadAndBothChannelsReachFullStrengthAtFiveHundredMetres()
    {
        const float heading = 270f, speed = 8f;
        const int seed = 73;
        var air = new AirReading(new WindReading(10, 4), 0);
        var curvedEdge = new SquallFront(heading, 0, speed, seed).DepthMetres(0, 0);
        // Vary the front plane at a fixed chart point and phase to compare the depth envelope.
        AirReading AtDepth(double depth) => new SquallFront(heading, depth - curvedEdge, speed, seed).SampleAir(air, 0, 0);

        Assert.AreEqual(air, AtDepth(-490));
        Assert.IsTrue(AtDepth(-70).Wind.Speed > air.Wind.Speed);
        Assert.AreEqual(0f, AtDepth(-50).RainRate);
        var early = AtDepth(-40);
        var edge = AtDepth(0);
        var interior = AtDepth(250);
        var nearPeak = AtDepth(475);
        var full = AtDepth(500);
        Assert.IsTrue(early.RainRate > 0f && early.RainRate < edge.RainRate);
        Assert.IsTrue(edge.RainRate < interior.RainRate && interior.RainRate < nearPeak.RainRate && nearPeak.RainRate < full.RainRate);
        Assert.IsTrue(edge.Wind.Speed < interior.Wind.Speed && interior.Wind.Speed < nearPeak.Wind.Speed && nearPeak.Wind.Speed < full.Wind.Speed);
        Assert.AreEqual(full, AtDepth(900));
        Assert.AreEqual(full, AtDepth(3000));
    }

    [TestMethod]
    public void RestoringLongPlaybackKeepsMotionAndGeometryAtTheSameChartCoordinates()
    {
        var wall = SquallFront.Approaching(-2828, 919, 112, 3400, 7.5f, -9001);
        wall.Advance(3600 * 24 * 50 + 0.125);
        var restored = new SquallFront(wall.FromDegrees, wall.InitialPlaneMetres, wall.SpeedMetresPerSecond, wall.Seed, wall.AgeSeconds);
        Assert.AreEqual(wall.AnimationSeconds, restored.AnimationSeconds);
        Assert.AreEqual(wall.DepthMetres(1024, -3720), restored.DepthMetres(1024, -3720));
        double previous = restored.DepthMetres(1024, -3720);
        restored.Advance(1d / 60);
        Assert.AreEqual(0.125, restored.DepthMetres(1024, -3720) - previous, 1e-7);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => restored.Advance(double.NaN));
    }

    [TestMethod]
    public void WindAndCoverQueriesRetainTheCurvedFrontAndItsBoundaries()
    {
        var air = new AirReading(new WindReading(313, 7), 2);
        foreach (var heading in new[] { 0f, 48f, 270f })
        {
            var wall = SquallFront.Approaching(11000, 30000, heading, 210, 8f, 73);
            wall.Advance(14);
            for (int dx = -3600; dx <= 3600; dx += 240)
            for (int dz = -2000; dz <= 2000; dz += 250)
            {
                double x = 11000 + dx, z = 30000 + dz;
                Assert.AreEqual(wall.SampleAir(air, x, z).Wind, wall.SampleWind(air.Wind, x, z));
                Assert.AreEqual(SquallFront.Cover(wall.DepthMetres(x, z)), wall.CoverAt(x, z));
                if (wall.WindCanReach(x, z, 100)) continue;
                foreach (var (a, b) in new[] { (100, 0), (-100, 0), (0, 100), (0, -100), (60, -80) })
                    Assert.AreEqual(air.Wind, wall.SampleWind(air.Wind, x + a, z + b));
            }
        }
    }
}
