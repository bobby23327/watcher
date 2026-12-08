using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class HazardLifecycleTests
{
    [DataTestMethod]
    [DataRow(0.01f, 0f)]
    [DataRow(0.02f, 0f)]
    [DataRow(0.01f, 2f)]
    [DataRow(0.02f, 2f)]
    public void RetirementDuringSpinUpDecaysFromTheCurrentStrength(float initialStrength, float elapsed)
    {
        var life = new HazardLifecycle(5f, 20f, 6f, initialStrength);
        if (elapsed > 0f) life.Advance(elapsed);
        float previous = life.Strength;
        Assert.IsTrue(previous is > 0f and < 1f);
        life.RetireEarly();
        Assert.AreEqual(previous, life.Strength);

        for (int i = 0; i < 24; i++)
        {
            life.RetireEarly();
            life.Advance(0.25f);
            Assert.IsTrue(life.Strength < previous);
            previous = life.Strength;
        }
        Assert.AreEqual(0f, life.Strength);
        Assert.IsTrue(life.IsFinished);
    }

    [TestMethod]
    public void RetirementDuringNaturalDecayPreservesItsRemainingTime()
    {
        var life = new HazardLifecycle(5f, 20f, 6f, 0.02f);
        life.Advance(27f);
        float current = life.Strength;
        life.RetireEarly();
        Assert.AreEqual(current, life.Strength);
        life.Advance(4f);
        Assert.IsTrue(life.IsFinished);
    }
}
