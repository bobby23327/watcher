using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Coast;

namespace Watcher.Domain.Tests.Coast;

[TestClass]
public class CoastalFloodTests
{
    [TestMethod]
    public void MonotonicSlopeHasNoBasins()
    {
        const int width = 7, height = 5;
        var terrain = new float[width * height];
        for (int i = 0; i < terrain.Length; i++) terrain[i] = i % width + i / width;
        var result = CoastalFlood.Bake(width, height, terrain);
        CollectionAssert.AreEqual(terrain, result.Barrier);
        CollectionAssert.AreEqual(new float[terrain.Length], result.PitDepth);
    }

    [TestMethod]
    public void ClosedPitFillsToTheRidge()
    {
        float[] terrain = SquareRings(7, [0f, 1.5f, 0.5f, 0.5f]);
        var result = CoastalFlood.Bake(7, 7, terrain);
        for (int index = 0; index < terrain.Length; index++)
        {
            if (terrain[index] != 0.5f) continue;
            Assert.AreEqual(1.5f, result.Barrier[index]);
            Assert.AreEqual(1.0f, result.PitDepth[index]);
        }
    }

    [TestMethod]
    public void OuterSillControlsBothNestedBasins()
    {
        float[] terrain = SquareRings(9, [0f, 2f, 0.8f, 1.2f, 0.3f]);
        var result = CoastalFlood.Bake(9, 9, terrain);
        Assert.AreEqual(2f, result.Barrier[4 * 9 + 2]);
        Assert.AreEqual(2f, result.Barrier[4 * 9 + 4]);
        Assert.AreEqual(1.7f, result.PitDepth[4 * 9 + 4], 0.00001f);
    }

    [TestMethod]
    public void DiagonalNotchProvidesTheLowestOutlet()
    {
        float[] terrain = SquareRings(7, [0f, 1.5f, 0.5f, 0.5f]);
        terrain[1 * 7 + 1] = 0.9f;
        var result = CoastalFlood.Bake(7, 7, terrain);
        Assert.AreEqual(0.9f, result.Barrier[3 * 7 + 3]);
        Assert.AreEqual(0.4f, result.PitDepth[3 * 7 + 3], 0.00001f);
    }

    [TestMethod]
    public void DeadzoneSuppressesStorageAndPreservesTheTrueSill()
    {
        float[] terrain = SquareRings(5, [0f, 0.01f, 0f]);
        var result = CoastalFlood.Bake(5, 5, terrain);
        Assert.AreEqual(0.01f, result.Barrier[12]);
        Assert.AreEqual(0f, result.PitDepth[12]);
    }

    [TestMethod]
    public void NonfiniteHeightsAndIncompleteGridsFailAtEntry()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CoastalFlood.Bake(1, 1, [float.NaN]));
        Assert.ThrowsException<ArgumentException>(() => CoastalFlood.Bake(2, 2, [1]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CoastalFlood.Bake(0, 1, []));
    }

    private static float[] SquareRings(int side, float[] heights)
    {
        var terrain = new float[side * side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            int ring = Math.Min(Math.Min(x, side - 1 - x), Math.Min(z, side - 1 - z));
            terrain[z * side + x] = heights[ring];
        }
        return terrain;
    }
}
