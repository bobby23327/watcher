using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Bridges;

namespace Watcher.Domain.Tests.Bridges;

[TestClass]
public sealed class BridgeConditionTests
{
    [TestMethod]
    public void EmptyConditionKeepsAllRailsAndBoardsIntact()
    {
        var plan = BridgeCondition.Compile(3, 3, [], []);
        Assert.AreEqual(0, plan.Breaks.Count);
        Assert.IsFalse(plan.TryGetBreak(new(1, HandrailSide.Left), out _));
        Assert.IsFalse(plan.IsWorn(new(0, 0)));
    }

    [TestMethod]
    public void OppositeRailsUseSeparateIndicesAndBoardsUseZeroBasedAddresses()
    {
        var plan = BridgeCondition.Compile(19, 3, [
            new(0.56f, HandrailSide.Right), new(0.56f, HandrailSide.Left),
            new(0, HandrailSide.Left), new(1, HandrailSide.Right)], [new(8, 1)]);
        Assert.AreEqual(4, plan.Breaks.Count);
        Assert.AreEqual(new HandrailSpan(11, HandrailSide.Right), plan.Breaks[0]);
        Assert.IsTrue(plan.TryGetBreak(new(11, HandrailSide.Left), out int index));
        Assert.AreEqual(1, index);
        Assert.AreEqual(1, plan.Breaks[2].Bay);
        Assert.AreEqual(17, plan.Breaks[3].Bay);
        Assert.IsTrue(plan.IsWorn(new(8, 1)));
        Assert.IsFalse(plan.IsWorn(new(8, 0)));
    }

    [TestMethod]
    public void RejectsOverlappingBreaksAndRepeatedOrInvalidPlanks()
    {
        Assert.ThrowsException<ArgumentException>(() => BridgeCondition.Compile(19, 3,
            [new(0.55f, HandrailSide.Right), new(0.54f, HandrailSide.Right)], []));
        Assert.ThrowsException<ArgumentException>(() => BridgeCondition.Compile(19, 3, [], [new(0, 0), new(0, 0)]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => BridgeCondition.Compile(19, 3, [], [new(-1, 0)]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => BridgeCondition.Compile(19, 3, [], [new(19, 0)]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => BridgeCondition.Compile(19, 3, [], [new(0, 3)]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => BridgeCondition.Compile(3, 3, [new(float.NaN, HandrailSide.Left)], []));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => BridgeCondition.Compile(3, 3, [new(0, (HandrailSide)7)], []));
    }
}
