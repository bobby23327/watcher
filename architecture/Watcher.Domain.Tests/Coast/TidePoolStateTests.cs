using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Coast;

namespace Watcher.Domain.Tests.Coast;

[TestClass]
public sealed class TidePoolStateTests
{
    private const float Sill = 0.5f;
    private const float LowTide = -1f;
    private const float DrainRate = 0.1f;
    private const float DryRate = 0.1f;
    private const float Tolerance = 0.00001f;

    private static TidePoolState Start(float reach) =>
        new([-0.2f, 0.1f, -0.4f], [Sill, Sill, -0.4f], [0.7f, 0.4f, 0f], reach, DrainRate, DryRate);

    [TestMethod]
    public void LowStartIsDryAndHighStartHasAHorizontalCappedSurface()
    {
        var dry = Start(LowTide);
        CollectionAssert.AreEqual(new[] { -0.2f, 0.1f, -0.4f }, dry.Levels);
        CollectionAssert.AreEqual(new float[3], dry.Wetness);
        var full = Start(Sill + 1f);
        CollectionAssert.AreEqual(new[] { Sill, Sill, -0.4f }, full.Levels);
        CollectionAssert.AreEqual(new[] { 1f, 1f, 1f }, full.Wetness);
    }

    [TestMethod]
    public void ExactContactRefillsInstantlyAndRecessionKeepsTheSurfaceHorizontal()
    {
        var state = Start(LowTide);
        Assert.IsTrue(state.Step(Sill, 0));
        Assert.IsFalse(state.Step(LowTide, 0));
        state.Step(LowTide, 1f);
        Assert.AreEqual(Sill - DrainRate, state.Levels[0], Tolerance);
        Assert.AreEqual(state.Levels[0], state.Levels[1]);
        Assert.AreEqual(1f, state.Wetness[0]);
        state.Step(Sill + 1, 0);
        Assert.AreEqual(Sill, state.Levels[0]);
        Assert.AreEqual(1f, state.Wetness[2]);
    }

    [TestMethod]
    public void DrainStopsAtBedAndWetSandFadesAfterItsWaterFilmIsExposed()
    {
        var state = Start(Sill);
        state.Step(LowTide, 8);
        CollectionAssert.AreEqual(new[] { -0.2f, 0.1f, -0.4f }, state.Levels);
        Assert.AreEqual(0.895f, state.Wetness[0], Tolerance);
        Assert.AreEqual(0.595f, state.Wetness[1], Tolerance);
        Assert.AreEqual(0.2f, state.Wetness[2], Tolerance);
        state.Step(LowTide, 10);
        CollectionAssert.AreEqual(new float[3], state.Wetness);
        Assert.IsFalse(state.Step(LowTide, 20));
    }

    [TestMethod]
    public void PausedNormalAndAcceleratedElapsedTimeAgreeAtTheSameSimulationInstant()
    {
        var paused = Start(Sill);
        Assert.IsFalse(paused.Step(LowTide, 0));
        Assert.AreEqual(Sill, paused.Levels[0]);
        var normal = Start(Sill);
        for (int i = 0; i < 80; i++) normal.Step(LowTide, 0.1f);
        var accelerated = Start(Sill);
        for (int i = 0; i < 4; i++) accelerated.Step(LowTide, 20 * 0.1f);
        for (int i = 0; i < normal.Levels.Length; i++)
        {
            Assert.AreEqual(normal.Levels[i], accelerated.Levels[i], Tolerance);
            Assert.AreEqual(normal.Wetness[i], accelerated.Wetness[i], Tolerance);
        }
    }

    [TestMethod]
    public void RepeatedCrossingsReportEachChangedCellOnceAndRetireDryCells()
    {
        var state = Start(LowTide);
        AssertChanged(state, Sill, 0, [0, 1, 2]);
        for (int cycle = 0; cycle < 3; cycle++)
        {
            AssertChanged(state, 0, 0, []);
            AssertChanged(state, Sill, 0, []);
            AssertChanged(state, 0, 1, [0, 1]);
            Assert.AreEqual(Sill - DrainRate, state.Levels[0], Tolerance);
            AssertChanged(state, LowTide, 1, [0, 1, 2]);
            Assert.AreEqual(Sill - 2 * DrainRate, state.Levels[0], Tolerance);
            AssertChanged(state, 0, 0, [2]);
            AssertChanged(state, Sill, 0, [0, 1]);
        }
        AssertChanged(state, LowTide, 100, [0, 1, 2]);
        AssertChanged(state, LowTide, 1, []);
    }

    [TestMethod]
    public void IsolatedLevelUsesTheOwnedSurveyAtAndBelowTheSill()
    {
        float[] barrier = [Sill, Sill], depth = [0.7f, 0];
        var state = new TidePoolState([-0.2f, Sill], barrier, depth, Sill, DrainRate, DryRate);
        barrier[0] = LowTide;
        depth[0] = 0;
        Assert.IsTrue(state.TryGetIsolatedLevel(0, Sill, out float full));
        Assert.AreEqual(Sill, full);
        state.Step(LowTide, 1);
        Assert.IsTrue(state.TryGetIsolatedLevel(0, LowTide, out float drained));
        Assert.AreEqual(Sill - DrainRate, drained, Tolerance);
        Assert.IsFalse(state.TryGetIsolatedLevel(1, LowTide, out float dry));
        Assert.AreEqual(0f, dry);
        Assert.IsFalse(state.TryGetIsolatedLevel(0, MathF.BitIncrement(Sill), out _));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => state.TryGetIsolatedLevel(-1, Sill, out _));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => state.TryGetIsolatedLevel(0, float.NaN, out _));
    }

    private static void AssertChanged(TidePoolState state, float reach, float elapsed, int[] cells)
    {
        Assert.AreEqual(cells.Length > 0, state.Step(reach, elapsed));
        CollectionAssert.AreEquivalent(cells, state.ChangedCells.ToArray());
    }

    [TestMethod]
    public void TwoTidesSharingOneSurveyRetainTheirOwnLevelsAndWetness()
    {
        var survey = new TidePoolSurvey([-0.2f], [Sill], [0.7f]);
        var dry = new TidePoolState(survey, LowTide, DrainRate, DryRate);
        var wet = new TidePoolState(survey, Sill, DrainRate, DryRate);
        wet.Step(LowTide, 1f);
        Assert.AreEqual(Sill - DrainRate, wet.Levels[0], Tolerance);
        Assert.AreEqual(-0.2f, dry.Levels[0]);
        Assert.AreEqual(0f, dry.Wetness[0]);
        dry.Step(Sill, 0);
        Assert.AreEqual(Sill, dry.Levels[0]);
        Assert.AreEqual(Sill - DrainRate, wet.Levels[0], Tolerance);
    }

    [TestMethod]
    public void InvalidSurveyOrElapsedTimeIsRejectedBeforeUpdatingAnyCell()
    {
        Assert.ThrowsException<ArgumentException>(() => new TidePoolState([], [], [], 0, DrainRate, DryRate));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new TidePoolState([1], [0], [0], 0, DrainRate, DryRate));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new TidePoolState([0], [0], [0], 0, -1, DryRate));
        var state = Start(LowTide);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => state.Step(Sill, -1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => state.Step(float.NaN, 1));
        CollectionAssert.AreEqual(new float[3], state.Wetness);
    }
}
