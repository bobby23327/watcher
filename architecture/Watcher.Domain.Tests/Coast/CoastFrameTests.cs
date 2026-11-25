using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Coast;

namespace Watcher.Domain.Tests.Coast;

[TestClass]
public sealed class CoastFrameTests
{
    [TestMethod]
    public void TranslatedQuarterTurnKeepsTheSameCoastalPointAndRotatesTheCurrent()
    {
        var station = new CoastFrame(new WorldXZ(new(400, -180)), new(0, -1));
        var point = new CoastXZ(new(-8, 23));
        Assert.AreEqual(new WorldXZ(new(423, -172)), station.ToWorld(point));
        Assert.AreEqual(point, station.ToCoast(station.ToWorld(point)));
        Assert.AreEqual(new Vector2(3, -2), station.ToWorldDirection(new(2, 3)));
        Assert.AreEqual(new Vector2(2, 3), station.ToCoastDirection(new(3, -2)));
    }

    [TestMethod]
    public void OperatingWaterIncludesItsBoundaryAndExcludesTheNextPosition()
    {
        var area = new OperatingWaters(new CoastXZ(new(-4, 12)), new(8, 6));
        Assert.IsTrue(area.Contains(new CoastXZ(new(4, 18))));
        Assert.IsFalse(area.Contains(new CoastXZ(new(4, 18.01f))));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new OperatingWaters(new CoastXZ(Vector2.Zero), new(3, -2)));
    }
}
