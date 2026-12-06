using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class BioluminescenceFieldTests
{
    [TestMethod]
    public void NorthReachCatalogValidatesAndClearsIslandsAndObstacles()
    {
        var catalog = BioluminescenceBeltCatalog.NorthReach;
        Assert.IsTrue(catalog.Length >= 5, "Expected curated North Reach navigation-corridor belts.");

        (float X, float Z, float MinClearance)[] landmarks =
        [
            (0f, 0f, 260f),        // WATCH 04
            (-1120f, 860f, 260f),  // LEGACY
            (0f, 1660f, 260f),     // KITTIWAKE
            (860f, 140f, 260f),    // SPIT
            (1580f, -340f, 260f),  // WRACK
            (560f, -1480f, 260f),  // SHOAL
            (535f, 832f, 180f),    // platform-01
            (-1014f, 321f, 180f),  // fortress-01
        ];

        for (int i = 0; i < catalog.Length; i++)
        {
            catalog[i].Validate();
            foreach (var (lx, lz, clearance) in landmarks)
            {
                float dx = catalog[i].ChartX - lx;
                float dz = catalog[i].ChartZ - lz;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                Assert.IsTrue(d >= clearance,
                    $"Belt '{catalog[i].Id}' at ({catalog[i].ChartX}, {catalog[i].ChartZ}) is too close ({d:F1} m) to landmark ({lx}, {lz}).");
            }
        }
    }

    [TestMethod]
    public void InvalidSpecsAndInputsFailFast()
    {
        Assert.ThrowsException<ArgumentException>(() =>
            new BioluminescenceBeltSpec("", "bad", 0f, 0f, 50f, 20f, 0f, 1f, 0f).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            new BioluminescenceBeltSpec("bad", "bad", 0f, 0f, 0f, 20f, 0f, 1f, 0f).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            new BioluminescenceBeltSpec("bad", "bad", 0f, 0f, 50f, -1f, 0f, 1f, 0f).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            new BioluminescenceBeltSpec("bad", "bad", 0f, 0f, 50f, 20f, 0f, 1.5f, 0f).Validate());

        var field = new BioluminescenceFieldState(BioluminescenceBeltCatalog.NorthReach);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            field.Step(new(-0.1f, 0f, 0f, 0f, -0.3f, false, 0f, 0f, true, false, 1f)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            field.Step(new(0.016f, float.NaN, 0f, 0f, -0.3f, false, 0f, 0f, true, false, 1f)));
    }

    [TestMethod]
    public void DarknessRespondsToNightCloudWallDeadCalmAndOverride()
    {
        float day = BioluminescenceFieldState.EvaluateDarkness(0.35f, false, 0f, 0f, false);
        float night = BioluminescenceFieldState.EvaluateDarkness(-0.25f, false, 0f, 0f, false);
        float dayStorm = BioluminescenceFieldState.EvaluateDarkness(0.30f, true, 0.90f, 0f, false);
        float nightDeadCalm = BioluminescenceFieldState.EvaluateDarkness(-0.25f, false, 0f, 1.0f, false);
        float forcedDay = BioluminescenceFieldState.EvaluateDarkness(0.55f, false, 0f, 1.0f, true);

        Assert.AreEqual(0f, day, 1e-5f);
        Assert.AreEqual(1f, night, 1e-5f);
        Assert.IsTrue(dayStorm >= 0.75f && dayStorm <= 0.85f, $"Expected strong cloud-wall darkness, got {dayStorm}.");
        Assert.IsTrue(nightDeadCalm > 0.35f && nightDeadCalm < 0.55f, $"Expected gentle dead-calm damping, got {nightDeadCalm}.");
        Assert.AreEqual(1f, forcedDay, 1e-5f);
    }

    [TestMethod]
    public void NearbyBeltSwitchesSmoothlyWithHysteresisAndFadesToZeroBeforeSwap()
    {
        var belts = new BioluminescenceBeltSpec[]
        {
            new("a", "A", 0f, 0f, 120f, 60f, 0f, 1f, 0f),
            new("b", "B", 360f, 0f, 120f, 60f, 0f, 1f, 0f),
        };
        var field = new BioluminescenceFieldState(belts);

        // Start near A.
        var s0 = field.Step(new(0.1f, 0f, 40f, 0f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.IsTrue(s0.Active);
        Assert.AreEqual("a", s0.BeltId);

        // Barely past midpoint (within hysteresis margin of 45m): stay on A.
        var sMid = field.Step(new(0.1f, 1f, 190f, 0f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.AreEqual("a", sMid.BeltId);

        // Well closer to B: must fade down smoothly across multiple steps before swapping to B.
        var sFade = field.Step(new(0.4f, 2f, 260f, 0f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.AreEqual("a", sFade.BeltId);
        Assert.IsTrue(sFade.Intensity < s0.Intensity * 0.85f, "Expected smooth fade-out prior to belt swap.");

        BioluminescenceSample afterSwap = sFade;
        for (int i = 0; i < 8; i++)
            afterSwap = field.Step(new(0.3f, 2.5f + i * 0.3f, 260f, 0f, -0.3f, false, 0f, 0f, true, false, 1f));

        Assert.AreEqual("b", afterSwap.BeltId);
        Assert.IsTrue(afterSwap.Active && afterSwap.Intensity > 0.7f);
    }

    [TestMethod]
    public void PinnedBeltOverridesCatalogAndFarAwayGoesInactive()
    {
        var field = new BioluminescenceFieldState(BioluminescenceBeltCatalog.NorthReach);

        var far = field.Step(new(0.1f, 0f, 5000f, 5000f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.IsFalse(far.Active, "Observer far from all belts must leave bioluminescence inactive.");

        var pinned = new BioluminescenceBeltSpec("pin", "Pin", 5020f, 5010f, 120f, 55f, 0.5f, 1f, 0f);
        field.PinBelt(pinned);
        var activePin = field.Step(new(0.1f, 0f, 5000f, 5000f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.IsTrue(activePin.Active && activePin.IsPinned && activePin.BeltId == "pin");

        field.ClearPinnedBelt();
        var cleared = field.Step(new(0.1f, 0f, 5000f, 5000f, -0.3f, false, 0f, 0f, true, false, 1f));
        Assert.IsFalse(cleared.Active);
    }
}
