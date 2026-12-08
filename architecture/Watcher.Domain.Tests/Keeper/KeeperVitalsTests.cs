using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Keeper;

namespace Watcher.Domain.Tests.Keeper;

[TestClass]
public sealed class KeeperVitalsTests
{
    [TestMethod]
    public void OrdinaryLandingIsSafeAndSevereImpactCanBeFatal()
    {
        var keeper = new KeeperVitals();
        Assert.AreEqual(5.5f * MathF.Sqrt(2f), KeeperVitals.SafeImpactSpeed, 1e-4f);
        Assert.IsFalse(keeper.ApplyImpact(3.65f));
        Assert.IsFalse(keeper.ApplyImpact(7.7f));
        Assert.IsFalse(keeper.ApplyImpact(KeeperVitals.SafeImpactSpeed));
        Assert.IsTrue(keeper.ApplyImpact(KeeperVitals.SafeImpactSpeed + 8.5f));
        Assert.AreEqual(50f, keeper.Health, 1e-3f);
        Assert.AreEqual(HealthChangeReason.Damage, keeper.LastChangeReason);
        Assert.IsTrue(keeper.ApplyImpact(KeeperVitals.LethalImpactSpeed));
        Assert.IsTrue(keeper.IsDown);
        Assert.IsFalse(keeper.TryHeal(100f));
    }

    [TestMethod]
    public void RegenerationWaitsThirtySecondsThenHealsFivePointsPerGameHour()
    {
        var keeper = new KeeperVitals();
        int notifications = 0;
        keeper.HealthChanged += _ => notifications++;

        Assert.IsTrue(keeper.ApplyDamage(40f));
        Assert.AreEqual(60f, keeper.Health);
        Assert.AreEqual(KeeperVitals.RegenerationDelaySeconds, keeper.SecondsUntilRegeneration, 1e-4f);

        Assert.IsFalse(keeper.AdvanceRegeneration(29.5f, 1f));
        Assert.AreEqual(60f, keeper.Health);
        Assert.AreEqual(0.5f, keeper.SecondsUntilRegeneration, 1e-4f);

        Assert.IsFalse(keeper.AdvanceRegeneration(0.5f, 0.02f));
        Assert.AreEqual(60f, keeper.Health);
        Assert.AreEqual(0f, keeper.SecondsUntilRegeneration, 1e-4f);

        Assert.IsTrue(keeper.AdvanceRegeneration(30f, 1f));
        Assert.AreEqual(65f, keeper.Health, 1e-4f);
        Assert.AreEqual(HealthChangeReason.Regeneration, keeper.LastChangeReason);
        Assert.AreEqual(2, notifications);

        Assert.IsTrue(keeper.AdvanceRegeneration(30f, 10f));
        Assert.AreEqual(KeeperVitals.FullHealth, keeper.Health);
        Assert.IsFalse(keeper.AdvanceRegeneration(30f, 1f));
        Assert.AreEqual(3, notifications);
    }

    [TestMethod]
    public void RegenerationSplitsStepAcrossCooldownAndRespectsPausedGameClock()
    {
        var keeper = new KeeperVitals();
        keeper.ApplyDamage(40f);

        // 60 real seconds spanning 2 game hours: first 30s satisfies cooldown, remaining 1 game hour heals 5 HP.
        Assert.IsTrue(keeper.AdvanceRegeneration(60f, 2f));
        Assert.AreEqual(65f, keeper.Health, 1e-4f);

        // Paused game clock (0 game hours) yields no regeneration even after cooldown elapsed.
        Assert.IsFalse(keeper.AdvanceRegeneration(30f, 0f));
        Assert.AreEqual(65f, keeper.Health, 1e-4f);
    }

    [TestMethod]
    public void DamageAndRestoreResetRegenerationDelayAndDownedKeeperCannotRegenerate()
    {
        var keeper = new KeeperVitals();
        keeper.ApplyDamage(20f);
        Assert.IsFalse(keeper.AdvanceRegeneration(25f, 0.8f));
        Assert.AreEqual(5f, keeper.SecondsUntilRegeneration, 1e-4f);

        keeper.ApplyDamage(10f);
        Assert.AreEqual(KeeperVitals.RegenerationDelaySeconds, keeper.SecondsUntilRegeneration, 1e-4f);
        Assert.IsFalse(keeper.AdvanceRegeneration(29f, 1f));
        Assert.AreEqual(70f, keeper.Health);

        keeper.Restore(70f);
        Assert.AreEqual(KeeperVitals.RegenerationDelaySeconds, keeper.SecondsUntilRegeneration, 1e-4f);
        Assert.IsFalse(keeper.AdvanceRegeneration(20f, 1f));
        Assert.AreEqual(70f, keeper.Health);

        keeper.ApplyDamage(KeeperVitals.FullHealth);
        Assert.IsTrue(keeper.IsDown);
        Assert.IsFalse(keeper.AdvanceRegeneration(120f, 4f));
        Assert.IsTrue(keeper.IsDown);

        Assert.ThrowsException<ArgumentOutOfRangeException>(() => keeper.AdvanceRegeneration(-1f, 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => keeper.AdvanceRegeneration(1f, -0.1f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => keeper.AdvanceRegeneration(float.NaN, 0f));
    }

    [TestMethod]
    public void CriticalInjuryDominatesUntilTreated()
    {
        var keeper = new KeeperVitals();
        keeper.ApplyDamage(74f);
        Assert.IsTrue(keeper.Tension.Current.Level is > .99f and < 1f);
        keeper.ApplyDamage(1f);
        keeper.Tension.Advance(10f);
        Assert.AreEqual(new TensionReading(1f, TensionSource.Injury), keeper.Tension.Current);
        keeper.TryHeal(25f);
        Assert.AreEqual(50f, keeper.Health);
        Assert.IsTrue(keeper.Tension.Current.Level is > 0f and < 1f);
    }

    [TestMethod]
    public void RepeatedWaterEntryStaysMildAndStoryCanReachFullTension()
    {
        var keeper = new KeeperVitals();
        keeper.Tension.EnterWater();
        var water = keeper.Tension.Current;
        keeper.Tension.EnterWater();
        Assert.AreEqual(water, keeper.Tension.Current);
        Assert.AreEqual(TensionSource.WaterEntry, water.DominantSource);
        Assert.IsTrue(water.Level < .2f);
        keeper.Tension.SetStoryLevel(1f);
        Assert.AreEqual(new TensionReading(1f, TensionSource.Story), keeper.Tension.Current);
        keeper.Tension.Advance(3f);
        keeper.Tension.SetStoryLevel(0f);
        Assert.AreEqual(default, keeper.Tension.Current);
    }

    [TestMethod]
    public void RestoreRecoversStoredHealthAndClearsMomentaryTension()
    {
        var keeper = new KeeperVitals();
        keeper.Tension.SetStoryLevel(1f);
        keeper.ApplyDamage(100f);
        keeper.Restore(78f);
        Assert.AreEqual(78f, keeper.Health);
        Assert.AreEqual(default, keeper.Tension.Current);
        Assert.IsTrue(keeper.TryHeal(25f));
        Assert.AreEqual(100f, keeper.Health);
        Assert.IsFalse(keeper.TryHeal(25f));
    }

    [TestMethod]
    public void RestoringAnInjuryResumesItsRemainingRegenerationDelay()
    {
        var original = new KeeperVitals();
        original.ApplyDamage(40f);
        original.AdvanceRegeneration(24f, 1f);

        var restored = new KeeperVitals();
        restored.Restore(original.Health, original.SecondsSinceDamage);
        Assert.AreEqual(24f, restored.SecondsSinceDamage);
        Assert.AreEqual(6f, restored.SecondsUntilRegeneration);
        Assert.IsTrue(restored.AdvanceRegeneration(12f, 1f));
        Assert.AreEqual(62.5f, restored.Health);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => restored.Restore(10f, float.NaN));
        Assert.AreEqual(62.5f, restored.Health);
    }
}
