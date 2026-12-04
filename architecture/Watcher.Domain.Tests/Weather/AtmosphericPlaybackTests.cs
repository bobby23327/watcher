using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class AtmosphericPlaybackTests
{
    private static AirReading Air(float wind, float rain) => new(new WindReading(270, wind), rain);

    [TestMethod]
    public void EntryWindIsSampledAtReplayAndStageCanForceADryBackground()
    {
        var dry = new StageAirDefinition(AirEvolution.EntryWindLull, 10, true, 0.8f, 1, 0);
        var air = new AtmosphericPlayback();
        air.SetSnapshot(Air(12, 30));
        air.Begin(dry, Air(6, 15), false);
        Assert.AreEqual(Air(12, 30), air.Current);
        air.Advance(1, 2, 0);
        Assert.AreEqual(15f, air.Current.RainRate);
        air.Advance(3, 2, 0);
        Assert.AreEqual(6f, air.Current.Wind.Speed);
        air.Advance(4, 2, 0);
        Assert.AreEqual(Air(0, 0), air.Current);
    }

    [TestMethod]
    public void IndependentOverridesPersistAcrossPreviewStages()
    {
        var stage = new StageAirDefinition(AirEvolution.Profile, 80, false, 1, 1, 0);
        var air = new AtmosphericPlayback();
        air.Begin(stage, Air(20, 80), false);
        air.Advance(1, 4, 0);
        float firstSpeed = air.Current.Wind.Speed;
        air.SetRain(13);
        air.Advance(1, 4, 0);
        Assert.IsTrue(air.Current.Wind.Speed > firstSpeed && air.Current.Wind.Speed < 20);
        air.Begin(stage, Air(10, 30), true);
        air.Advance(4, 4, 0);
        Assert.AreEqual(Air(10, 13), air.Current);
        air.Begin(stage, Air(10, 30), false);
        air.Advance(4, 4, 0);
        Assert.AreEqual(Air(10, 30), air.Current);
    }

    [TestMethod]
    public void HeldGustStageContinuesAfterItsNominalDuration()
    {
        var stage = new StageAirDefinition(AirEvolution.GustFront, 1, false, 1, 1, 0.5f);
        var air = new AtmosphericPlayback();
        air.Begin(stage, Air(20, 80), false);
        air.Advance(30, 2, 0);
        Assert.AreEqual(Air(20, 80), air.Current);
        air.Advance(1, 2, 1);
        Assert.AreEqual(Air(30, 80), air.Current);
    }
}
