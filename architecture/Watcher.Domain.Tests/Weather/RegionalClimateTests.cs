using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class RegionalClimateTests
{
    private const int TestSeed = 47149;
    private const double TwelveMinuteDay = 720d;
    private const double TwentyMinuteDay = 1200d;

    [TestMethod]
    public void SynopticEvolutionScalesProportionallyWithDaySeconds()
    {
        var field = new RegionalClimateField(RegionalClimateProfile.NorthReach);
        var fast = field.EvaluateSynoptic(TestSeed, playbackSeconds: 90d, daySeconds: TwelveMinuteDay, solarHour: 15d);
        var slow = field.EvaluateSynoptic(TestSeed, playbackSeconds: 150d, daySeconds: TwentyMinuteDay, solarHour: 15d);

        Assert.AreEqual(3.0d, fast.ClimateHours, 1e-9);
        Assert.AreEqual(fast.ClimateHours, slow.ClimateHours, 1e-9);
        Assert.AreEqual(fast.PressureHpa, slow.PressureHpa, 1e-5f);
        Assert.AreEqual(fast.PressureTrendHpaPerHour, slow.PressureTrendHpaPerHour, 1e-5f);
        Assert.AreEqual(fast.PrevailingWind, slow.PrevailingWind);
    }

    [TestMethod]
    public void PressureTrendMatchesNumericalDerivativeAndDiurnalBoostsAfternoon()
    {
        var field = new RegionalClimateField(RegionalClimateProfile.NorthReach);
        const double hours = 4.5d;
        const double epsHours = 1e-4d;
        double secondsPerHour = TwelveMinuteDay / 24d;
        var center = field.EvaluateSynoptic(TestSeed, hours * secondsPerHour, TwelveMinuteDay, solarHour: 12d);
        var before = field.EvaluateSynoptic(TestSeed, (hours - epsHours) * secondsPerHour, TwelveMinuteDay, solarHour: 12d);
        var after = field.EvaluateSynoptic(TestSeed, (hours + epsHours) * secondsPerHour, TwelveMinuteDay, solarHour: 12d);
        float numerical = (after.PressureHpa - before.PressureHpa) / (float)(2d * epsHours);

        Assert.AreEqual(numerical, center.PressureTrendHpaPerHour, 0.05f);
        Assert.IsTrue(center.PressureHpa is >= 988f and <= 1028f);

        var afternoon = field.EvaluateSynoptic(TestSeed, 180d, TwelveMinuteDay, solarHour: 15d);
        var predawn = field.EvaluateSynoptic(TestSeed, 180d, TwelveMinuteDay, solarHour: 3d);
        Assert.IsTrue(afternoon.Instability > predawn.Instability);
        Assert.IsTrue(afternoon.PrevailingWind.Speed > predawn.PrevailingWind.Speed);
    }

    [TestMethod]
    public void SpatialWindDiffersAcrossKilometresWhileRemainingBoundedAndPrunable()
    {
        var field = new RegionalClimateField(RegionalClimateProfile.NorthReach);
        var watch = field.SampleWindAt(TestSeed, 0d, 0d, 120d, TwelveMinuteDay, 14d);
        var kittiwake = field.SampleWindAt(TestSeed, 0d, 1660d, 120d, TwelveMinuteDay, 14d);
        var legacy = field.SampleWindAt(TestSeed, -1120d, 860d, 120d, TwelveMinuteDay, 14d);
        var eastOffshore = field.SampleWindAt(TestSeed, 2400d, -900d, 120d, TwelveMinuteDay, 14d);

        foreach (var sample in new[] { watch, kittiwake, legacy, eastOffshore })
            Assert.IsTrue(sample.Speed is >= 1.0f and <= 14.0f, $"Unexpected daily wind speed: {sample.Speed}");

        bool distinctSpeeds = MathF.Abs(watch.Speed - kittiwake.Speed) > 0.25f
            || MathF.Abs(watch.Speed - legacy.Speed) > 0.25f
            || MathF.Abs(watch.Speed - eastOffshore.Speed) > 0.25f;
        bool distinctBearings = MathF.Abs(watch.FromDegrees - kittiwake.FromDegrees) > 2f
            || MathF.Abs(watch.FromDegrees - eastOffshore.FromDegrees) > 2f;
        Assert.IsTrue(distinctSpeeds && distinctBearings, "Kilometre-scale points did not show spatial wind variation.");

        // Zero radius or zero active weight must always prune cleanly.
        Assert.IsFalse(field.WindVariesWithin(TestSeed, 0d, 0d, 0f, 120d, TwelveMinuteDay, 14d, 1f));
        Assert.IsFalse(field.WindVariesWithin(TestSeed, 0d, 0d, 80f, 120d, TwelveMinuteDay, 14d, 0f));
        // Over a 1.5 km span, full climate weight should detect variation.
        Assert.IsTrue(field.WindVariesWithin(TestSeed, 0d, 0d, 1500f, 120d, TwelveMinuteDay, 14d, 1f));
    }

    [TestMethod]
    public void CloudWallConvergesPreFrontalWindAndExcludesWallCoverAndNorthAuroraShowers()
    {
        var field = new RegionalClimateField(RegionalClimateProfile.NorthReach);
        var wall = SquallFront.Approaching(0d, 0d, fromDegrees: 225f, distanceMetres: 4000f, speedMetresPerSecond: 15f, seed: 77, mature: true);

        // Pick a time where prevailing wind is far from 225 degrees.
        double chosenTime = 0d;
        float maxInitialArc = 0f;
        for (int h = 0; h < 48; h++)
        {
            double t = h * 30d;
            var syn = field.EvaluateSynoptic(TestSeed, t, TwelveMinuteDay, 12d);
            float arc = MathF.Abs((syn.PrevailingWind.FromDegrees - 225f + 540f) % 360f - 180f);
            if (arc > maxInitialArc) { maxInitialArc = arc; chosenTime = t; }
        }
        Assert.IsTrue(maxInitialArc > 25f, "Synoptic wind never drifted far enough from 225 degrees to test convergence.");

        var freeWind = field.SampleWindAt(TestSeed, 0d, 0d, chosenTime, TwelveMinuteDay, 12d, cloudWall: null);
        var coupledWind = field.SampleWindAt(TestSeed, 0d, 0d, chosenTime, TwelveMinuteDay, 12d, cloudWall: wall);
        float freeArc = MathF.Abs((freeWind.FromDegrees - 225f + 540f) % 360f - 180f);
        float coupledArc = MathF.Abs((coupledWind.FromDegrees - 225f + 540f) % 360f - 180f);
        Assert.IsTrue(coupledArc < freeArc, $"Expected cloud-wall convergence toward 225°, got {freeArc:F1}° -> {coupledArc:F1}°.");

        // Check deterministic shower placement respects wall cover and north aurora exclusion.
        int spawned = 0;
        for (int window = 0; window < 40; window++)
        {
            var candidate = field.EvaluateShowerWindow(TestSeed, window, TwelveMinuteDay, 0d, 0d, 1d, 1f, wall, protectNorthAurora: true);
            if (candidate is not { } shower) continue;
            spawned++;
            Assert.IsTrue(wall.CoverAt(shower.SpawnEastMetres, shower.SpawnSouthMetres) <= 0.10f);
            double angleFromNorth = Math.Abs(Math.Atan2(shower.SpawnEastMetres, -shower.SpawnSouthMetres) * (180d / Math.PI));
            Assert.IsTrue(angleFromNorth > field.Profile.AuroraExclusionHalfAngleDegrees);
            Assert.IsTrue(shower.PeakRainMillimetresPerHour is >= 8f and <= 28f);
        }
        Assert.IsTrue(spawned > 0, "No shower candidates spawned across 40 windows.");
    }

    [TestMethod]
    public void ClimateBlendStateTransitionsSmoothlyAndSnapsWhenImmediate()
    {
        var blend = new ClimateBlendState();
        blend.SetImmediate(0f, 0f);
        blend.SetTargets(1f, 0.5f, transitionSeconds: 10f);
        blend.Advance(5d);
        Assert.AreEqual(0.5f, blend.WindWeight, 1e-4f);
        Assert.AreEqual(0.25f, blend.ShowerWeight, 1e-4f);
        blend.Advance(5d);
        Assert.AreEqual(1f, blend.WindWeight, 1e-6f);
        Assert.AreEqual(0.5f, blend.ShowerWeight, 1e-6f);
        blend.SetImmediate(0f, 0f);
        Assert.AreEqual(0f, blend.WindWeight);
        Assert.AreEqual(0f, blend.ShowerWeight);
    }

    [TestMethod]
    public void WeatherTimelineHonorsCustomAutomaticSelectorAndRejectsOutOfRangeIndex()
    {
        var fair = new WeatherProgramDefinition([180d]);
        var storm = new WeatherProgramDefinition([300d]);
        int picks = 0;
        var timeline = new WeatherTimeline([fair, storm], seed: 11, selectAutomatic: (_, _) => picks++ < 2 ? 0 : 1);
        timeline.NextAutomatic();
        Assert.AreSame(fair, timeline.Stage.Program);
        timeline.Advance(180d, _ => { });
        Assert.AreSame(fair, timeline.Stage.Program);
        timeline.Advance(180d, _ => { });
        Assert.AreSame(fair, timeline.Stage.Program);
        timeline.Advance(180d, _ => { });
        Assert.AreSame(storm, timeline.Stage.Program);

        var broken = new WeatherTimeline([fair, storm], seed: 11, selectAutomatic: (_, _) => 99);
        broken.NextAutomatic();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => broken.Advance(180d, _ => { }));
    }

    [TestMethod]
    public void InvalidClimateParametersFailFast()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RegionalClimateProfile { SpatialWavelengthMetres = 0f }.Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RegionalClimateProfile { MaxClimateShowers = 5 }.Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RegionalClimateProfile { MinPressureHpa = 1030f, MaxPressureHpa = 1020f }.Validate());
        var field = new RegionalClimateField(RegionalClimateProfile.NorthReach);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => field.EvaluateSynoptic(1, -1d, TwelveMinuteDay, 12d));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => field.EvaluateSynoptic(1, 0d, TwelveMinuteDay, 24d));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => field.SampleWindAt(1, double.NaN, 0d, 0d, TwelveMinuteDay, 12d));
    }
}
