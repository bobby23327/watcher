using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Numerics;
using Watcher.Domain.Environment;

namespace Watcher.Domain.Tests;

[TestClass]
public class EnvironmentRuleTests
{
    [TestMethod]
    public void DrainageStartsAfterTheRunoffThresholdRegardlessOfStepSize()
    {
        var single = new SurfaceSaturation();
        var stepped = new SurfaceSaturation();
        single.Advance(40, 0, Vector2.Zero, 9);
        for (int i = 0; i < 9; i++) stepped.Advance(40, 0, Vector2.Zero, 1);
        Assert.AreEqual(single.Pool, stepped.Pool, 0.00001f);
        Assert.IsTrue(single.Pool > 0);
    }

    [TestMethod]
    public void DepartureCanInterruptApproachAndRecallOffshoreBirds()
    {
        Assert.AreEqual((GullActivity.Landing, DepartureAction.Launch), GullFlightDecisions.Evaluate(GullActivity.Landing, true, 2));
        Assert.AreEqual((GullActivity.Soaring, DepartureAction.Continue), GullFlightDecisions.Evaluate(GullActivity.Offshore, false, 2));
        Assert.IsTrue(GullFlightDecisions.ApproachCost(5, 0, 1) < GullFlightDecisions.ApproachCost(5, 2, -1));
    }
}
