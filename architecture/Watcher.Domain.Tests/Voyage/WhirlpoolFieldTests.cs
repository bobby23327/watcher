using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class WhirlpoolFieldTests
{
    private static WhirlpoolSlot SampleSlot(WhirlpoolTier tier = WhirlpoolTier.Medium, float spinSign = 1f, float invAspect = 1.08f)
    {
        var spec = WhirlpoolSettings.Default.Tier(tier);
        float radius = (spec.DiameterMeters.Min + spec.DiameterMeters.Max) * 0.25f;
        float depth = (spec.DepthMeters.Min + spec.DepthMeters.Max) * 0.5f;
        float rim = (spec.RimHeightMeters.Min + spec.RimHeightMeters.Max) * 0.5f;
        return new(
            Id: 1, Tier: tier, ChartX: 120f, ChartZ: -80f, OuterRadius: radius, CoreRatio: spec.CoreRadiusRatio,
            Depth: depth, RimHeight: rim, Strength: 1f, Phase: 0.7f,
            EllipseCos: MathF.Cos(0.4f), EllipseSin: MathF.Sin(0.4f), InvAspect: invAspect,
            ArmCount: 4, SeedFraction: 0.37f,
            SignedSwirlSpeed: spinSign * spec.SwirlSpeedMps.Max,
            RadialSpeed: spec.RadialSpeedMps.Max,
            FoamIntensity: spec.FoamIntensity, WaveDamping: spec.WaveDamping,
            MistIntensity: spec.MistIntensity, AudioRangeMeters: spec.AudioRangeMeters,
            HazardSeverity: spec.HazardSeverity);
    }

    [TestMethod]
    public void DefaultSettingsValidateAndInvalidBoundariesFailFast()
    {
        WhirlpoolSettings.Default.Validate();
        foreach (WhirlpoolTier tier in Enum.GetValues<WhirlpoolTier>())
            WhirlpoolSettings.Default.Tier(tier).Validate();

        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WhirlpoolSettings.Default with { MaxActiveSlots = 0 }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WhirlpoolSettings.Default with { MaxActiveSlots = WhirlpoolSettings.HardSlotLimit + 1 }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (WhirlpoolSettings.Default.Large with { MinimumChartDepthMeters = 4f }).Validate());
    }

    [TestMethod]
    public void SettingsEnforcePublishedFoamAndMistLimitsAtMaximumMultipliers()
    {
        var settings = WhirlpoolSettings.Default with { FoamMultiplier = 2f, MistIntensityMultiplier = 2f };
        var tier = settings.ExtraLarge with
        {
            FoamIntensity = WhirlpoolSlot.MaxFoamIntensity / settings.FoamMultiplier,
            MistIntensity = WhirlpoolSlot.MaxMistIntensity / settings.MistIntensityMultiplier,
        };
        settings = settings with { ExtraLarge = tier };
        settings.Validate();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { ExtraLarge = tier with { FoamIntensity = 2f } }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { ExtraLarge = tier with { MistIntensity = 2f } }).Validate());
    }

    [TestMethod]
    public void GameplaySpawnRequiresEnabledSettingsAndBothAuthoredBudgets()
    {
        var settings = WhirlpoolSettings.Default with { MaxActiveSlots = 2, MaxMajorActive = 1 };
        Assert.IsTrue(settings.CanSpawnGameplay(WhirlpoolTier.Large, 1, 0));
        Assert.IsFalse(settings.CanSpawnGameplay(WhirlpoolTier.Large, 1, 1));
        Assert.IsTrue(settings.CanSpawnGameplay(WhirlpoolTier.Medium, 1, 1));
        Assert.IsFalse(settings.CanSpawnGameplay(WhirlpoolTier.Medium, 2, 1));
        Assert.IsFalse((settings with { Enabled = false }).CanSpawnGameplay(WhirlpoolTier.Small, 0, 0));
    }

    [TestMethod]
    public void FunnelCenterMatchesConfiguredDepthAndZeroOutsideRadius()
    {
        var slot = SampleSlot(WhirlpoolTier.Large);
        var center = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX, slot.ChartZ, 0.22f);
        Assert.AreEqual(-slot.Depth, center.Height, 1e-4f);
        Assert.AreEqual(0f, center.GradientX, 1e-4f);
        Assert.AreEqual(0f, center.GradientZ, 1e-4f);
        Assert.AreEqual(1f - slot.WaveDamping, center.AmbientWaveGain, 1e-4f);

        var outside = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX + slot.OuterRadius + 0.1f, slot.ChartZ, 0.22f);
        Assert.AreEqual(0f, outside.Height);
        Assert.AreEqual(0f, outside.GradientX);
        Assert.AreEqual(0f, outside.GradientZ);
        Assert.AreEqual(1f, outside.AmbientWaveGain);
    }

    [DataTestMethod]
    [DataRow(0.15f, 0.25f, 1f)]
    [DataRow(0.55f, -0.30f, 1f)]
    [DataRow(-0.62f, 0.45f, -1f)]
    [DataRow(0.75f, 0.20f, -1f)]
    public void AnalyticGradientMatchesFiniteDifference(float rx, float rz, float spin)
    {
        var slot = SampleSlot(WhirlpoolTier.Large, spinSign: spin, invAspect: 1.12f);
        float x = slot.ChartX + rx * slot.OuterRadius;
        float z = slot.ChartZ + rz * slot.OuterRadius;
        const float eps = 1e-3f;

        var sample = WhirlpoolField.SampleSlotSurface(in slot, x, z, 0.22f);
        float hx = (WhirlpoolField.SampleSlotSurface(in slot, x + eps, z, 0.22f).Height
            - WhirlpoolField.SampleSlotSurface(in slot, x - eps, z, 0.22f).Height) / (2f * eps);
        float hz = (WhirlpoolField.SampleSlotSurface(in slot, x, z + eps, 0.22f).Height
            - WhirlpoolField.SampleSlotSurface(in slot, x, z - eps, 0.22f).Height) / (2f * eps);

        Assert.AreEqual(hx, sample.GradientX, 5e-3f);
        Assert.AreEqual(hz, sample.GradientZ, 5e-3f);
    }

    [DataTestMethod]
    [DataRow(1f)]
    [DataRow(-1f)]
    public void VisualSpiralRotationDirectionMatchesPhysicalTangentialFlow(float spinSign)
    {
        var slot = SampleSlot(WhirlpoolTier.Medium, spinSign: spinSign, invAspect: 1f);
        WhirlpoolSlot[] array = [slot];
        float sampleX = slot.ChartX + slot.OuterRadius * 0.68f;
        float sampleZ = slot.ChartZ;
        var flow = WhirlpoolField.SampleFlow(array, sampleX, sampleZ);

        Assert.IsTrue(flow.VelocityZ * spinSign > 0.5f, $"Expected tangential Z sign {spinSign}, got {flow.VelocityZ}.");
        Assert.IsTrue(flow.VelocityX < -0.1f, $"Expected inward radial X < 0, got {flow.VelocityX}.");

        float dt = 0.05f;
        var later = slot with { Phase = slot.Phase + dt };
        float dZ = spinSign * dt * slot.OuterRadius * 0.68f;
        float hNow = WhirlpoolField.SampleSlotSurface(in slot, sampleX, sampleZ, 0.22f).Height;
        float hMoved = WhirlpoolField.SampleSlotSurface(in later, sampleX, sampleZ + dZ, 0.22f).Height;
        float hOpposite = WhirlpoolField.SampleSlotSurface(in later, sampleX, sampleZ - dZ, 0.22f).Height;
        Assert.IsTrue(MathF.Abs(hMoved - hNow) < MathF.Abs(hOpposite - hNow));
    }

    [TestMethod]
    public void LifecycleEnvelopeSpinsUpSustainsAndDecaysCleanly()
    {
        Assert.AreEqual(0f, WhirlpoolField.LifecycleEnvelope(0f, 8f, 60f, 10f));
        Assert.AreEqual(0.5f, WhirlpoolField.LifecycleEnvelope(4f, 8f, 60f, 10f), 1e-4f);
        Assert.AreEqual(1f, WhirlpoolField.LifecycleEnvelope(30f, 8f, 60f, 10f));
        Assert.AreEqual(0.5f, WhirlpoolField.LifecycleEnvelope(73f, 8f, 60f, 10f), 1e-4f);
        Assert.AreEqual(0f, WhirlpoolField.LifecycleEnvelope(78f, 8f, 60f, 10f));
    }

    [TestMethod]
    public void CoarseGridSpanAttenuatesSmallFunnelWithoutSpiking()
    {
        var small = SampleSlot(WhirlpoolTier.Small);
        float fine = WhirlpoolField.SampleSlotSurface(in small, small.ChartX, small.ChartZ, 0.22f).Height;
        float coarse = WhirlpoolField.SampleSlotSurface(in small, small.ChartX, small.ChartZ, 14.08f).Height;
        Assert.IsTrue(fine < -0.5f);
        Assert.AreEqual(0f, coarse);
    }

    [TestMethod]
    public void StormIncreasesMajorTierSelectionWeightAndOverlapCheckGuardsSeparation()
    {
        var settings = WhirlpoolSettings.Default;
        int fairMajor = 0, stormMajor = 0;
        const int samples = 200;
        for (int i = 0; i < samples; i++)
        {
            double u = (i + 0.5) / samples;
            if (WhirlpoolSettings.IsMajor(settings.ChooseTier(u, 0f, true))) fairMajor++;
            if (WhirlpoolSettings.IsMajor(settings.ChooseTier(u, 1f, true))) stormMajor++;
        }
        Assert.IsTrue(stormMajor > fairMajor * 2);

        WhirlpoolSlot[] existing = [SampleSlot(WhirlpoolTier.Medium)];
        Assert.IsTrue(WhirlpoolField.OverlapsAny(existing, existing[0].ChartX + existing[0].OuterRadius + 10f, existing[0].ChartZ, 15f, 16f));
        Assert.IsFalse(WhirlpoolField.OverlapsAny(existing, existing[0].ChartX + existing[0].OuterRadius + 40f, existing[0].ChartZ, 15f, 16f));
    }

    [TestMethod]
    public void PointedFunnelHasSteepInnerConeAndSmoothRoundedApex()
    {
        var slot = SampleSlot(WhirlpoolTier.Large, spinSign: 1f, invAspect: 1f) with { RimHeight = 0f };
        var apex = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX, slot.ChartZ, 0.22f);
        var innerWall = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX + slot.OuterRadius * 0.10f, slot.ChartZ, 0.22f);
        var midWall = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX + slot.OuterRadius * 0.25f, slot.ChartZ, 0.22f);
        var outerWall = WhirlpoolField.SampleSlotSurface(in slot, slot.ChartX + slot.OuterRadius * 0.50f, slot.ChartZ, 0.22f);

        Assert.AreEqual(0f, MathF.Sqrt(apex.GradientX * apex.GradientX + apex.GradientZ * apex.GradientZ), 1e-4f, "Apex must be smoothly rounded.");
        float innerSlope = MathF.Sqrt(innerWall.GradientX * innerWall.GradientX + innerWall.GradientZ * innerWall.GradientZ);
        float outerSlope = MathF.Sqrt(outerWall.GradientX * outerWall.GradientX + outerWall.GradientZ * outerWall.GradientZ);
        Assert.IsTrue(innerSlope > outerSlope * 1.8f, $"Inner pointed cone wall ({innerSlope:F3}) must be much steeper than outer shoulder ({outerSlope:F3}).");
        Assert.IsTrue(midWall.Height > -slot.Depth * 0.62f, $"Quarter-radius depth ({midWall.Height:F2} m) should narrow toward a pointed cone rather than a flat-bottomed bowl.");
    }
}
