using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class RogueWaveFieldTests
{
    private static RogueWaveSlot SampleSlot(RogueWaveTier tier = RogueWaveTier.FreakWave, float headingRad = 0.55f)
    {
        var spec = RogueWaveSettings.Default.Tier(tier);
        float height = (spec.HeightMeters.Min + spec.HeightMeters.Max) * 0.5f;
        return new(
            Id: 7,
            Tier: tier,
            ChartX: 240f,
            ChartZ: -160f,
            DirX: MathF.Cos(headingRad),
            DirZ: MathF.Sin(headingRad),
            HalfLength: (spec.HalfLengthMeters.Min + spec.HalfLengthMeters.Max) * 0.5f,
            HalfThickness: (spec.HalfThicknessMeters.Min + spec.HalfThicknessMeters.Max) * 0.5f,
            Height: height,
            TroughDepth: height * spec.TroughDepthRatio,
            Strength: 1f,
            Phase: 2.3f,
            SeedFraction: 0.41f,
            Steepness: 0.84f,
            SpeedMps: 13.5f,
            FoamIntensity: spec.FoamIntensity,
            SprayIntensity: spec.SprayIntensity,
            ChopIntensity: spec.ChopIntensity,
            WaveBoost: spec.WaveBoost,
            HazardSeverity: spec.HazardSeverity,
            AudioRangeMeters: spec.AudioRangeMeters);
    }

    [TestMethod]
    public void DefaultSettingsValidateAndInvalidBoundsFailFast()
    {
        RogueWaveSettings.Default.Validate();
        foreach (RogueWaveTier tier in Enum.GetValues<RogueWaveTier>())
            RogueWaveSettings.Default.Tier(tier).Validate();

        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (RogueWaveSettings.Default with { MaxActiveSlots = 0 }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (RogueWaveSettings.Default with { MaxActiveSlots = RogueWaveSettings.HardSlotLimit + 1 }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (SampleSlot() with { DirX = 0f, DirZ = 0f }).Validate());
    }

    [TestMethod]
    public void SettingsEnforcePublishedFoamSprayAndChopLimitsAtMaximumMultipliers()
    {
        var settings = RogueWaveSettings.Default with { FoamMultiplier = 2.5f, SprayMultiplier = 2.5f, ChopMultiplier = 2f };
        var tier = settings.MonsterWall with
        {
            FoamIntensity = RogueWaveSlot.MaxFoamIntensity / settings.FoamMultiplier,
            SprayIntensity = RogueWaveSlot.MaxSprayIntensity / settings.SprayMultiplier,
            ChopIntensity = RogueWaveSlot.MaxChopIntensity / settings.ChopMultiplier,
        };
        settings = settings with { MonsterWall = tier };
        settings.Validate();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { MonsterWall = tier with { FoamIntensity = 2.5f } }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { MonsterWall = tier with { SprayIntensity = 2.5f } }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { MonsterWall = tier with { ChopIntensity = 2f } }).Validate());
    }

    [TestMethod]
    public void GameplaySpawnRequiresEnabledSettingsAndAuthoredRoom()
    {
        var settings = RogueWaveSettings.Default with { MaxActiveSlots = 1 };
        Assert.IsTrue(settings.CanSpawnGameplay(0));
        Assert.IsFalse(settings.CanSpawnGameplay(1));
        Assert.IsFalse((settings with { Enabled = false }).CanSpawnGameplay(0));
    }

    [TestMethod]
    public void FastLongLivedWaveHasNoCrestDiscontinuityAtTheFormerPhaseWrap()
    {
        var slot = SampleSlot(RogueWaveTier.MonsterWall) with { SpeedMps = 26f };
        const float frameSeconds = 1f / 60f;
        const float transverseMeters = 8f;
        var previous = RogueWaveField.SampleCrestRibbon(in slot, transverseMeters);
        for (int frame = 0; frame < 160 * 60; frame++)
        {
            float phase = RogueWaveField.AdvancePhase(slot.Phase, frameSeconds, slot.SpeedMps);
            Assert.IsTrue(phase > slot.Phase);
            slot = slot with { Phase = phase };
            var current = RogueWaveField.SampleCrestRibbon(in slot, transverseMeters);
            Assert.IsTrue(MathF.Abs(current.Bend - previous.Bend) < 0.11f);
            Assert.IsTrue(MathF.Abs(current.Lobe - previous.Lobe) < 0.016f);
            previous = current;
        }
        Assert.IsTrue(slot.Phase > RogueWaveField.Tau * 64f);
    }

    [TestMethod]
    public void VerticalBoundCoversOverlappingMonsterWallsAndTheirAmbientBoost()
    {
        const float ambientWaveBound = 6f;
        var wall = SampleSlot(RogueWaveTier.MonsterWall, headingRad: 0f) with { Phase = 0f, SeedFraction = 0f, Height = 6.1f };
        RogueWaveSlot[] slots = [wall, wall with { Id = wall.Id + 1 }];
        float bound = RogueWaveField.ComputeVerticalBound(slots, ambientWaveBound);
        var crest = RogueWaveField.SampleSurface(slots, wall.ChartX, wall.ChartZ, 0.22f);
        float boostedCrest = crest.Height + (crest.AmbientWaveGain - 1f) * ambientWaveBound;
        Assert.IsTrue(crest.Height > RogueWaveField.ComputeVerticalBound([wall], 0f));
        Assert.IsTrue(crest.AmbientWaveGain > 1f);
        Assert.IsTrue(bound >= boostedCrest, $"Combined crest {boostedCrest} exceeded culling bound {bound}.");
    }

    [TestMethod]
    public void FrontFaceIsSteeperThanSurfableBackSlopeAndPrecededByTrough()
    {
        // Use zero chop/meander-aligned comparison along the centerline at heading 0 (+X).
        var slot = SampleSlot(RogueWaveTier.FreakWave, headingRad: 0f) with { ChopIntensity = 0f };
        var (bend, _) = RogueWaveField.SampleCrestRibbon(in slot, 0f);
        float crestX = slot.ChartX + bend;

        var peak = RogueWaveField.SampleSlotSurface(in slot, crestX, slot.ChartZ, 0.22f);
        var front = RogueWaveField.SampleSlotSurface(in slot, crestX + slot.HalfThickness * 0.35f, slot.ChartZ, 0.22f);
        var back = RogueWaveField.SampleSlotSurface(in slot, crestX - slot.HalfThickness * 0.35f, slot.ChartZ, 0.22f);
        var trough = RogueWaveField.SampleSlotSurface(in slot, crestX + slot.HalfThickness * 0.88f, slot.ChartZ, 0.22f);

        Assert.IsTrue(peak.Height > 2.5f, $"Expected high crest peak, got {peak.Height}");
        Assert.IsTrue(front.Height < back.Height,
            $"Steep front drop ({front.Height:0.00} m) should be steeper than longer back slope ({back.Height:0.00} m).");
        Assert.IsTrue(trough.Height < -0.5f, $"Expected preceding deep trough ahead of crest, got {trough.Height}");
        Assert.IsTrue(peak.AmbientWaveGain > 1.25f, $"Expected local FFT wave boost on crest, got {peak.AmbientWaveGain}");
    }

    [TestMethod]
    public void JaggedChopBreaksSmoothRidgeProfile()
    {
        var smooth = SampleSlot(RogueWaveTier.MonsterWall, headingRad: 0f) with { ChopIntensity = 0f };
        var choppy = smooth with { ChopIntensity = 1.4f };

        float maxDelta = 0f;
        for (int i = -12; i <= 12; i++)
        {
            float t = i * 4.5f;
            var (bend, _) = RogueWaveField.SampleCrestRibbon(in choppy, t);
            float hSmooth = RogueWaveField.SampleSlotSurface(in smooth, smooth.ChartX + bend, smooth.ChartZ + t, 0.22f).Height;
            float hChoppy = RogueWaveField.SampleSlotSurface(in choppy, choppy.ChartX + bend, choppy.ChartZ + t, 0.22f).Height;
            maxDelta = MathF.Max(maxDelta, MathF.Abs(hChoppy - hSmooth));
        }
        Assert.IsTrue(maxDelta > 0.65f, $"Expected substantial choppy crest variation (>0.65m), got {maxDelta:0.00}m");
    }

    [DataTestMethod]
    [DataRow(0.0f, 0.0f)]
    [DataRow(0.32f, 0.28f)]
    [DataRow(-0.65f, -0.40f)]
    [DataRow(0.85f, 0.55f)]
    [DataRow(-1.60f, 0.72f)]
    public void AnalyticGradientMatchesFiniteDifference(float uFactor, float tFactor)
    {
        var slot = SampleSlot(RogueWaveTier.MonsterWall, headingRad: 0.78f);
        float s = uFactor * slot.HalfThickness;
        float t = tFactor * slot.HalfLength;
        float x = slot.ChartX + s * slot.DirX - t * slot.DirZ;
        float z = slot.ChartZ + s * slot.DirZ + t * slot.DirX;
        const float eps = 1e-3f;

        var sample = RogueWaveField.SampleSlotSurface(in slot, x, z, 0.22f);
        float hx = (RogueWaveField.SampleSlotSurface(in slot, x + eps, z, 0.22f).Height
            - RogueWaveField.SampleSlotSurface(in slot, x - eps, z, 0.22f).Height) / (2f * eps);
        float hz = (RogueWaveField.SampleSlotSurface(in slot, x, z + eps, 0.22f).Height
            - RogueWaveField.SampleSlotSurface(in slot, x, z - eps, 0.22f).Height) / (2f * eps);

        Assert.AreEqual(hx, sample.GradientX, 5e-3f);
        Assert.AreEqual(hz, sample.GradientZ, 5e-3f);
    }

    [TestMethod]
    public void StrictlyZeroOutsideCompactSupportBounds()
    {
        var slot = SampleSlot(RogueWaveTier.FreakWave, headingRad: 1.1f);
        RogueWaveField.ComputeBounds(in slot, out float minX, out float minZ, out float maxX, out float maxZ);

        float[] testX = [minX - 0.5f, maxX + 0.5f, slot.ChartX, slot.ChartX];
        float[] testZ = [slot.ChartZ, slot.ChartZ, minZ - 0.5f, maxZ + 0.5f];
        for (int i = 0; i < testX.Length; i++)
        {
            var sample = RogueWaveField.SampleSlotSurface(in slot, testX[i], testZ[i], 0.22f);
            Assert.AreEqual(0f, sample.Height);
            Assert.AreEqual(0f, sample.GradientX);
            Assert.AreEqual(0f, sample.GradientZ);
            Assert.AreEqual(1f, sample.AmbientWaveGain);
        }
    }

    [TestMethod]
    public void CrestSurgeFlowMatchesPropagationDirectionAndDistinguishesBackSlope()
    {
        var slot = SampleSlot(RogueWaveTier.FreakWave, headingRad: 0.4f);
        RogueWaveSlot[] slots = [slot];
        var (bend, _) = RogueWaveField.SampleCrestRibbon(in slot, 0f);

        float crestX = slot.ChartX + bend * slot.DirX;
        float crestZ = slot.ChartZ + bend * slot.DirZ;
        var atCrest = RogueWaveField.SampleFlow(slots, crestX, crestZ);
        float forwardFlow = atCrest.VelocityX * slot.DirX + atCrest.VelocityZ * slot.DirZ;
        Assert.IsTrue(forwardFlow > 3.5f, $"Expected strong forward surge at crest, got {forwardFlow}");
        Assert.IsTrue(atCrest.CrestFactor > 0.8f);

        float backS = bend - slot.HalfThickness * 0.65f;
        var atBack = RogueWaveField.SampleFlow(slots, slot.ChartX + backS * slot.DirX, slot.ChartZ + backS * slot.DirZ);
        Assert.IsTrue(atBack.BackSlopeFactor > 0.7f, $"Expected strong surfable back slope signal, got {atBack.BackSlopeFactor}");
    }
}
