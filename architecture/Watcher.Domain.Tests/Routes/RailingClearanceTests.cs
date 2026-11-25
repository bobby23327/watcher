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
    public void ApproachUsesItsFootprintAndElevation()
    {
        var rules = new RailingClearance([], [new(new(-2,-3), new(2,3), 20)], 1, 0, 0);
        Assert.IsTrue(rules.IsOpen(new(-4,21,0), new(4,21,0)));
        Assert.IsFalse(rules.IsOpen(new(-4,19,0), new(4,19,0)));
        Assert.IsFalse(rules.IsOpen(new(3,21,0), new(4,21,0)));
    }

    [TestMethod]
    public void FixtureIdentifiersHaveOrdinalValueEquality()
    {
        Assert.AreEqual(new FixtureId("beacon"), new FixtureId("beacon"));
        Assert.AreNotEqual(new FixtureId("beacon"), new FixtureId("Beacon"));
        Assert.ThrowsException<ArgumentException>(() => new FixtureId("  "));
    }
}
