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
        Assert.IsFalse(keeper.ApplyImpact(3.65f));
        Assert.IsTrue(keeper.ApplyImpact(8f));
        Assert.IsTrue(keeper.Health is > 25f and < 100f);
        Assert.IsTrue(keeper.ApplyImpact(14f));
        Assert.IsTrue(keeper.IsDown);
        Assert.IsFalse(keeper.TryHeal(100f));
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
}
