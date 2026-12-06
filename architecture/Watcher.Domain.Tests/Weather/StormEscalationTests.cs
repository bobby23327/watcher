using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Stations;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class StormEscalationTests
{
    [TestMethod]
    public void EvacuationProfileIncreasesWindRainAndSquallMonotonically()
    {
        var profile = StormEscalationProfile.Evacuation;
        var previous = profile.Evaluate(0d);
        Assert.AreEqual(StormEscalationProfile.DefaultStartWindSpeed, previous.MinWindSpeed, 1e-4f);
        Assert.AreEqual(0f, previous.MinRainRate, 1e-4f);
        Assert.AreEqual(0f, previous.MinSquallWeight, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultStartLightningFrequencyMultiplier, previous.LightningFrequencyMultiplier, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultStartHillStrength, previous.MinHillStrength, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultStartOffshoreRiseMeters, previous.MinOffshoreRiseMeters, 1e-4f);

        for (double seconds = 60d; seconds <= profile.RampDurationSeconds + 120d; seconds += 60d)
        {
            var current = profile.Evaluate(seconds);
            Assert.IsTrue(current.MinWindSpeed >= previous.MinWindSpeed,
                $"Wind decreased at {seconds}s: {previous.MinWindSpeed} -> {current.MinWindSpeed}");
            Assert.IsTrue(current.MinRainRate >= previous.MinRainRate,
                $"Rain decreased at {seconds}s: {previous.MinRainRate} -> {current.MinRainRate}");
            Assert.IsTrue(current.MinSquallWeight >= previous.MinSquallWeight,
                $"Squall weight decreased at {seconds}s: {previous.MinSquallWeight} -> {current.MinSquallWeight}");
            Assert.IsTrue(current.LightningFrequencyMultiplier >= previous.LightningFrequencyMultiplier,
                $"Lightning frequency decreased at {seconds}s: {previous.LightningFrequencyMultiplier} -> {current.LightningFrequencyMultiplier}");
            Assert.IsTrue(current.MinHillStrength >= previous.MinHillStrength,
                $"Hill strength decreased at {seconds}s: {previous.MinHillStrength} -> {current.MinHillStrength}");
            Assert.IsTrue(current.MinOffshoreRiseMeters >= previous.MinOffshoreRiseMeters,
                $"Offshore rise decreased at {seconds}s: {previous.MinOffshoreRiseMeters} -> {current.MinOffshoreRiseMeters}");
            if (seconds <= profile.RampDurationSeconds)
            {
                Assert.IsTrue(current.MinWindSpeed > previous.MinWindSpeed,
                    $"Wind failed to increase at {seconds}s.");
                Assert.IsTrue(current.MinRainRate > previous.MinRainRate,
                    $"Rain failed to increase at {seconds}s.");
                Assert.IsTrue(current.LightningFrequencyMultiplier > previous.LightningFrequencyMultiplier,
                    $"Lightning frequency failed to increase at {seconds}s.");
                Assert.IsTrue(current.MinHillStrength > previous.MinHillStrength,
                    $"Hill strength failed to increase at {seconds}s.");
                Assert.IsTrue(current.MinOffshoreRiseMeters > previous.MinOffshoreRiseMeters,
                    $"Offshore rise failed to increase at {seconds}s.");
            }
            else
            {
                Assert.AreEqual(StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier, current.LightningFrequencyMultiplier, 1e-4f);
                Assert.AreEqual(StormEscalationProfile.DefaultPeakHillStrength, current.MinHillStrength, 1e-4f);
                Assert.AreEqual(StormEscalationProfile.DefaultPeakOffshoreRiseMeters, current.MinOffshoreRiseMeters, 1e-4f);
            }
            previous = current;
        }

        Assert.AreEqual(StormEscalationProfile.DefaultPeakWindSpeed, previous.MinWindSpeed, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakRainRate, previous.MinRainRate, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultMaxSquallWeight, previous.MinSquallWeight, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier, previous.LightningFrequencyMultiplier, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakHillStrength, previous.MinHillStrength, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakOffshoreRiseMeters, previous.MinOffshoreRiseMeters, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier,
            profile.Evaluate(profile.RampDurationSeconds * 3d).LightningFrequencyMultiplier, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakHillStrength,
            profile.Evaluate(profile.RampDurationSeconds * 3d).MinHillStrength, 1e-4f);
        Assert.AreEqual(StormEscalationProfile.DefaultPeakOffshoreRiseMeters,
            profile.Evaluate(profile.RampDurationSeconds * 3d).MinOffshoreRiseMeters, 1e-4f);
    }

    [TestMethod]
    public void EscalationRejectsInvalidLightningFrequencyBounds()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startLightningFrequencyMultiplier: 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startLightningFrequencyMultiplier: 2f, peakLightningFrequencyMultiplier: 1.5f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, lightningFrequencyExponent: 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startHillStrength: -0.1f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startHillStrength: 0.7f, peakHillStrength: 0.5f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, hillStrengthExponent: 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startOffshoreRiseMeters: -1f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, startOffshoreRiseMeters: 20f, peakOffshoreRiseMeters: 10f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, peakOffshoreRiseMeters: StormEscalationProfile.MaximumOffshoreRiseMeters + 1f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new StormEscalationProfile(
            225f, 5f, 20f, 0f, 40f, 600d, offshoreRiseExponent: 0f));
    }

    [TestMethod]
    public void EscalationRespectsManualOverridesAndStrongerNaturalWeather()
    {
        var reading = StormEscalationProfile.Evacuation.Evaluate(720d);
        var baseline = new AirReading(new WindReading(90f, 6f), 2f);

        var escalated = reading.Apply(baseline, overridesWind: false, overridesRain: false);
        Assert.AreEqual(reading.MinWindSpeed, escalated.Wind.Speed, 1e-4f);
        Assert.AreEqual(reading.MinRainRate, escalated.RainRate, 1e-4f);

        var stronger = new AirReading(new WindReading(225f, 34f), 64f);
        var preserved = reading.Apply(stronger, overridesWind: false, overridesRain: false);
        Assert.AreEqual(34f, preserved.Wind.Speed, 1e-4f);
        Assert.AreEqual(64f, preserved.RainRate, 1e-4f);

        var overridden = reading.Apply(baseline, overridesWind: true, overridesRain: true);
        Assert.AreEqual(baseline, overridden);
    }

    [TestMethod]
    public void TowerWakeSequenceStaggersHarbourTowerAndBeaconIgnition()
    {
        var start = TowerWakeSequence.Evaluate(0f);
        Assert.AreEqual(0f, start.HarbourDieselLight, 1e-4f);
        Assert.AreEqual(0f, start.PorchAndBaseLight, 1e-4f);
        Assert.AreEqual(0f, start.BeaconBeamGain, 1e-4f);
        Assert.AreEqual(0f, start.BeaconRotorSpeedFraction, 1e-4f);

        var dieselPhase = TowerWakeSequence.Evaluate(1.2f);
        Assert.IsTrue(dieselPhase.HarbourDieselLight > 0.5f && dieselPhase.DieselAudioGain > 0.5f);
        Assert.AreEqual(0f, dieselPhase.PorchAndBaseLight, 1e-4f);
        Assert.AreEqual(0f, dieselPhase.BeaconBeamGain, 1e-4f);

        var climbingTower = TowerWakeSequence.Evaluate(2.2f);
        Assert.IsTrue(climbingTower.PorchAndBaseLight >= 0.99f);
        Assert.IsTrue(climbingTower.WatchFloorLight > 0.2f);
        Assert.AreEqual(0f, climbingTower.LanternDeckLight, 1e-4f);

        var preheat = TowerWakeSequence.Evaluate(2.9f);
        Assert.IsTrue(preheat.BeaconChamberGain > 0.1f && preheat.BeaconColorWarmth < 0.4f);
        Assert.IsTrue(preheat.BeaconBeamGain < 0.1f);

        var overshoot = TowerWakeSequence.Evaluate(4.25f);
        Assert.IsTrue(overshoot.BeaconBeamGain > 1.05f);
        Assert.IsTrue(overshoot.BeaconColorWarmth > 0.9f);
        Assert.IsTrue(overshoot.BeaconRotorSpeedFraction > 0.5f);

        var settled = TowerWakeSequence.Evaluate(TowerWakeSequence.TotalDurationSeconds);
        Assert.AreEqual(TowerWakeSample.Steady, settled);
    }
}
