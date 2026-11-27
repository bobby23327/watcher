using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class SquallFrontTests
{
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
}
