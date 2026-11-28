using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Locomotion;

namespace Watcher.Domain.Tests;

[TestClass]
public class LocomotionTests
{
    [TestMethod]
    public void NeutralInputCannotRequestJumpOrDive()
    {
        var input = LocomotionInput.Neutral;
        Assert.AreEqual(Vector2.Zero, input.Horizontal);
        Assert.IsFalse(input.Jump || input.Fast);
        Assert.AreEqual(0f, input.Lift);
        Assert.AreEqual(1f, new LocomotionInput(new(2, 0), false, false, 0).Horizontal.Length());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new LocomotionInput(Vector2.Zero, false, false, float.NaN));
    }

    [TestMethod]
    public void WaterEntryAndExitUseSeparateDepths()
    {
        var water = new WaterMovement();
        var neutral = LocomotionInput.Neutral;
        water.Place(0, 1.58f);
        water.Observe(1, neutral, hasFloor: true);
        Assert.AreEqual(WaterMedium.Land, water.Medium);
        water.Observe(WaterMovement.ChestDepth, neutral, hasFloor: true);
        Assert.AreEqual(WaterMedium.Surface, water.Medium);
        water.Observe(1, neutral, hasFloor: true);
        Assert.AreEqual(WaterMedium.Surface, water.Medium);
        water.Observe(2, new(Vector2.Zero, false, false, -1), hasFloor: false);
        water.Observe(1.6f, neutral, hasFloor: false);
        Assert.AreEqual(WaterMedium.Diving, water.Medium);
        water.Observe(1, neutral, hasFloor: false);
        Assert.AreEqual(WaterMedium.Surface, water.Medium);
        water.Observe(WaterMovement.WadingDepth - 0.01f, neutral, hasFloor: true);
        Assert.AreEqual(WaterMedium.Land, water.Medium);
        water.Place(2, 1.58f);
        Assert.AreEqual(WaterMedium.Diving, water.Medium);
    }

    [TestMethod]
    public void AnUnsupportedSwimmerKeepsSwimmingThroughAWaveTrough()
    {
        var water = new WaterMovement();
        var neutral = LocomotionInput.Neutral;
        water.Place(0, 1.58f);
        foreach (float depth in new[] { WaterMovement.ChestDepth, 0.88f, 0.45f, 0.02f, 0.8f, 1.4f })
        {
            water.Observe(depth, neutral, hasFloor: false);
            Assert.AreEqual(WaterMedium.Surface, water.Medium, $"Foot immersion {depth} m.");
            Assert.AreEqual(depth, water.Depth);
        }
        water.Observe(0.45f, neutral, hasFloor: true);
        Assert.AreEqual(WaterMedium.Land, water.Medium);
    }

    [TestMethod]
    public void DryFeetLeaveWaterBeforeAFloorContactIsAvailable()
    {
        var water = new WaterMovement();
        foreach (float dryDepth in new[] { 0f, -0.1f })
        {
            water.Place(2f, 1.58f);
            water.Observe(dryDepth, LocomotionInput.Neutral, hasFloor: false);
            Assert.AreEqual(WaterMedium.Land, water.Medium);
        }
    }

    [TestMethod]
    public void GaitRequiresGroundedTravelAndAlternatesFeet()
    {
        var gait = new Gait();
        Assert.IsFalse(gait.TryAdvance(false, 3, 4, out _));
        Assert.IsFalse(gait.TryAdvance(true, 0, 4, out _));
        Assert.IsFalse(gait.TryAdvance(true, 0.2f, 2, out _));
        Assert.IsTrue(gait.TryAdvance(true, 0.2f, 2, out var first));
        Assert.IsTrue(first.Left);
        Assert.AreEqual(0f, first.Pace);
        Assert.IsFalse(gait.TryAdvance(true, 0.5f, 5, out _));
        Assert.IsTrue(gait.TryAdvance(true, 0.8f, 5, out var second));
        Assert.IsFalse(second.Left);
        Assert.AreEqual(1f, second.Pace);
    }

    [TestMethod]
    public void CargoNeedsContinuousStableSupportThenSustainedFlotation()
    {
        var state = new Stranding();
        var still = new SupportMotion(0.2f, 0, 0);
        Assert.IsFalse(state.Advance(1, still, () => true));
        Assert.IsFalse(state.Advance(2, still with { SpeedSquared = 1 }, () => throw new Exception("Unnecessary probe")));
        Assert.IsFalse(state.Advance(1, still, () => true));
        Assert.IsTrue(state.Advance(0.25f, still, () => true));
        Assert.IsTrue(state.Stranded);
        var rising = still with { Lift = 1 };
        Assert.IsFalse(state.Advance(2, rising, () => true));
        Assert.IsFalse(state.Advance(0.3f, rising, () => false));
        Assert.IsTrue(state.Advance(0.16f, rising, () => false));
        Assert.IsFalse(state.Stranded);
    }
}
