using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Routes;
using Watcher.Domain.Stations;

namespace Watcher.Domain.Tests.Routes;

[TestClass]
public sealed class RailingClearanceTests
{
    [TestMethod]
    public void MovingAJunctionMovesTheOpeningOnEitherSide()
    {
        var origin = new Vector3(2, 5, 3);
        var moved = origin + Vector3.UnitX * 10;
        foreach (var fork in new[] { origin, moved })
        {
            var rules = new RailingClearance([fork], [], 1.25f, 1.6f, 0.6f);
            Assert.IsTrue(rules.IsOpen(fork - Vector3.UnitX * 3, fork + Vector3.UnitX * 3));
            Assert.IsFalse(rules.IsOpen(fork + Vector3.UnitY * 2, fork + Vector3.UnitY * 3));
            Assert.IsFalse(rules.IsOpen(fork + Vector3.UnitZ * 2, fork + Vector3.UnitZ * 2));
        }
    }

    [TestMethod]
    public void ASlopedSpanMustBeInsideTheRadiusAtAGateHeight()
    {
        var rules = new RailingClearance([Vector3.Zero], [], 1.25f, 1.6f, 0.6f);
        var high = new Vector3(1.2f, 1.8f, 0f);
        var low = new Vector3(3.2f, 1.3f, 0f);
        Assert.IsFalse(rules.IsOpen(high, low));
        Assert.IsFalse(rules.IsOpen(low, high));
        Assert.IsTrue(rules.IsOpen(high, new(1.2f, 1.3f, 0f)));
    }

    [TestMethod]
    public void ApproachUsesItsFootprintAndElevation()
    {
        var rules = new RailingClearance([], [new(new(-2,-3), new(2,3), 20)], 1, 0, 0);
        Assert.IsTrue(rules.IsOpen(new(-4,21,0), new(4,21,0)));
        Assert.IsFalse(rules.IsOpen(new(-4,19,0), new(4,19,0)));
        Assert.IsFalse(rules.IsOpen(new(3,21,0), new(4,21,0)));
    }

    [TestMethod]
    public void WestSaddleLeavesTheSouthCircuitSupportOutsideTheGate()
    {
        var rules = new RailingClearance([], [new(new(-4.85f, 11.15f), new(-2.15f, 13.85f), 16.65f)], 1, 0, 0);
        var foot = new Vector3(-2.1631f, 18, 10.0935f);
        var clip = new Vector3(-1.2518f, 18, 11.6805f);
        Assert.IsFalse(rules.IsOpen(foot, clip));
        Assert.IsFalse(rules.IsOpen(clip, foot));
    }

    [TestMethod]
    public void ApproachClipsThroughLinesAndIncludesContactWithItsBoundary()
    {
        var rules = new RailingClearance([], [new(new(0, 0), new(2, 2), 0)], 1, 0, 0);
        Assert.IsTrue(rules.IsOpen(new(-1, 1, -1), new(3, 1, 3)));
        Assert.IsTrue(rules.IsOpen(new(-1, 1, 1), new(1, 1, -1)));
        Assert.IsTrue(rules.IsOpen(new(0, 1, 0), new(0, 1, 0)));
        Assert.IsFalse(rules.IsOpen(new(-1, 1, 0), new(-1, 1, 2)));
    }

    [TestMethod]
    public void FixtureIdentifiersHaveOrdinalValueEquality()
    {
        Assert.AreEqual(new FixtureId("beacon"), new FixtureId("beacon"));
        Assert.AreNotEqual(new FixtureId("beacon"), new FixtureId("Beacon"));
        Assert.ThrowsException<ArgumentException>(() => new FixtureId("  "));
    }
}
