using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Environment;

namespace Watcher.Domain.Tests;

[TestClass]
public class GullFlightCycleTests
{
    private static GullFlightProfile Profile() => new([1, 1, 1, 1, 1, 1, 1], 0.3, 0.2, 0.6);

    [TestMethod]
    public void ToeOffSplitsTheStepAfterThePlantedInterval()
    {
        var motion = new GullFlightCycle(Profile());
        motion.Advance(GullClip.Turn, 0.9);
        Assert.AreEqual(0.2f, motion.PlantedSeconds(0.2f));
        motion.Advance(GullClip.Takeoff, 0.2);
        Assert.AreEqual(0.1f, motion.PlantedSeconds(0.2f), 0.00001f);
    }

    [TestMethod]
    public void DownstrokeFollowsTheAuthoredPowerMarkers()
    {
        var motion = new GullFlightCycle(Profile());
        motion.Advance(GullClip.Flap, 0.4);
        Assert.AreEqual(1f, motion.StrokeLift(), 0.00001f);
        motion.Advance(GullClip.Flap, 0.5);
        Assert.AreEqual(0f, motion.StrokeLift());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new GullFlightProfile([1, 1, 1, 1, 1, 1, 1], 0.3, 0.6, 0.2));
    }
}
