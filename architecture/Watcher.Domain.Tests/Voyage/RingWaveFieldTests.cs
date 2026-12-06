using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class RingWaveFieldTests
{
    private static readonly RingWaveSlot Slot = new(
        Id: 7, ChartX: 140f, ChartZ: -88f, RadiusMeters: 94f, HalfThicknessMeters: 17f,
        Height: 7f, TroughDepth: 4f, Strength: 0.85f, Phase: 2.3f, SeedFraction: 0.41f,
        Steepness: 0.86f, SpeedMps: 14.5f, FoamIntensity: 1.4f, SprayIntensity: 1.1f,
        ImpactBoilStrength: 0.8f, ImpactCraterDepth: 2.6f, WaveBoost: 0.65f, HazardSeverity: 1.1f, AudioRangeMeters: 550f);

    [TestMethod]
    public void SlotValidationRejectsInvalidFields()
    {
        Slot.Validate();
        Invalid(Slot with { ChartX = float.NaN }, nameof(Slot.ChartX));
        Invalid(Slot with { ChartZ = float.PositiveInfinity }, nameof(Slot.ChartZ));
        Invalid(Slot with { RadiusMeters = -1f }, nameof(Slot.RadiusMeters));
        Invalid(Slot with { HalfThicknessMeters = 0f }, nameof(Slot.HalfThicknessMeters));
        Invalid(Slot with { Height = float.PositiveInfinity }, nameof(Slot.Height));
        Invalid(Slot with { TroughDepth = -1f }, nameof(Slot.TroughDepth));
        Invalid(Slot with { Strength = 1.01f }, nameof(Slot.Strength));
        Invalid(Slot with { Phase = float.NegativeInfinity }, nameof(Slot.Phase));
        Invalid(Slot with { SeedFraction = 1f }, nameof(Slot.SeedFraction));
        Invalid(Slot with { Steepness = float.NaN }, nameof(Slot.Steepness));
        Invalid(Slot with { SpeedMps = -1f }, nameof(Slot.SpeedMps));
        Invalid(Slot with { FoamIntensity = 4.01f }, nameof(Slot.FoamIntensity));
        Invalid(Slot with { SprayIntensity = -0.1f }, nameof(Slot.SprayIntensity));
        Invalid(Slot with { ImpactBoilStrength = 1.01f }, nameof(Slot.ImpactBoilStrength));
        Invalid(Slot with { ImpactCraterDepth = 10.01f }, nameof(Slot.ImpactCraterDepth));
        Invalid(Slot with { WaveBoost = 1.51f }, nameof(Slot.WaveBoost));
        Invalid(Slot with { HazardSeverity = 3.01f }, nameof(Slot.HazardSeverity));
        Invalid(Slot with { AudioRangeMeters = float.PositiveInfinity }, nameof(Slot.AudioRangeMeters));
    }

    [TestMethod]
    public void ImpactHasFiniteCenterAndSmoothCraterAndRebound()
    {
        var forming = Slot with { RadiusMeters = 4f };
        var center = RingWaveField.SampleSlotSurface(in forming, forming.ChartX, forming.ChartZ, 0f);
        Assert.AreEqual(-forming.ImpactCraterDepth * forming.Strength, center.Height);
        Assert.AreEqual(0f, center.GradientX);
        Assert.AreEqual(0f, center.GradientZ);
        Assert.AreEqual(default, RingWaveField.SampleFlow([forming], forming.ChartX, forming.ChartZ));
        var nearCenter = RingWaveField.SampleSlotSurface(in forming, forming.ChartX + 0.001f, forming.ChartZ - 0.001f, 0f);
        Assert.AreEqual(center.Height, nearCenter.Height, 1e-5f);
        Assert.AreEqual(0f, nearCenter.GradientX, 1e-3f);
        Assert.AreEqual(0f, nearCenter.GradientZ, 1e-3f);
        AssertGradient(in forming, forming.ChartX + 2.4f, forming.ChartZ + 1.8f, 0.25f);

        float reboundRadius = 28f / MathF.Sqrt(3f);
        var rebound = RingWaveField.SampleSlotSurface(in Slot, Slot.ChartX + reboundRadius, Slot.ChartZ, 0f);
        Assert.AreEqual(3.5f * Slot.ImpactBoilStrength * Slot.Strength, rebound.Height, 1e-4f);
        Assert.AreEqual(FlatSurface, RingWaveField.SampleSlotSurface(in Slot, Slot.ChartX + 28f, Slot.ChartZ, 0f));
        AssertGradient(in Slot, Slot.ChartX + 8.3f, Slot.ChartZ + 6.4f, 0.25f);
        AssertGradient(in Slot, Slot.ChartX - 16.3f, Slot.ChartZ + 10.4f, 0.25f);
    }

    [TestMethod]
    public void MainCrestPrecedesSurfableBackAndRaisesOneSecondaryCrest()
    {
        const float angle = 0.86f;
        var crest = SurfaceAt(in Slot, angle, 0f);
        var front = SurfaceAt(in Slot, angle, 0.22f);
        var back = SurfaceAt(in Slot, angle, -0.22f);
        var trough = SurfaceAt(in Slot, angle, 0.78f);
        var tail = SurfaceAt(in Slot, angle, -1.65f);
        Assert.AreEqual(Slot.Height * Slot.Strength * RingWaveField.SampleCrestRing(in Slot, angle).Lobe, crest.Height, 1e-4f);
        Assert.IsTrue(front.Height < back.Height);
        Assert.IsTrue(MathF.Abs(RadialSlope(front, angle)) > 3f * MathF.Abs(RadialSlope(back, angle)));
        Assert.AreEqual(-Slot.Strength * Slot.TroughDepth, trough.Height, 1e-4f);
        Assert.AreEqual(0.28f * crest.Height, tail.Height, 1e-4f);
        Assert.IsTrue(tail.Height > SurfaceAt(in Slot, angle, -1.90f).Height);
        Assert.IsTrue(crest.AmbientWaveGain > 1f);
    }

    [DataTestMethod]
    [DataRow(0f, -3.12f, 0f)]
    [DataRow(0.22f, 0.72f, 0.25f)]
    [DataRow(-0.53f, 1.82f, 0.25f)]
    [DataRow(0.78f, 0.49f, 0.25f)]
    [DataRow(1.27f, 2.03f, 0f)]
    [DataRow(-1.65f, -2.54f, 0.25f)]
    [DataRow(-1.83f, -0.51f, 6f)]
    [DataRow(0.32f, -0.92f, 26f)]
    public void AnalyticNormalMatchesHeightFiniteDifference(float u, float angle, float gridSpan)
    {
        var (x, z) = CrestRelativePoint(in Slot, angle, u);
        AssertGradient(in Slot, x, z, gridSpan);
    }

    [TestMethod]
    public void CrestClosesAcrossAllHeadingsAndLobesFilterOutOnCoarseGrids()
    {
        float smallestOffset = float.PositiveInfinity, largestOffset = float.NegativeInfinity;
        float smallestHeight = float.PositiveInfinity, largestHeight = float.NegativeInfinity;
        for (int i = 0; i < 24; i++)
        {
            float heading = MathF.Tau * i / 24f;
            var shape = RingWaveField.SampleCrestRing(in Slot, heading);
            var wrapped = RingWaveField.SampleCrestRing(in Slot, heading + MathF.Tau);
            var peak = SurfaceAt(in Slot, heading, 0f);
            Assert.AreEqual(shape.RadiusOffset, wrapped.RadiusOffset, 2e-5f);
            Assert.AreEqual(shape.Lobe, wrapped.Lobe, 2e-5f);
            Assert.IsTrue(peak.Height > 0.6f * Slot.Height * Slot.Strength);
            smallestOffset = MathF.Min(smallestOffset, shape.RadiusOffset);
            largestOffset = MathF.Max(largestOffset, shape.RadiusOffset);
            smallestHeight = MathF.Min(smallestHeight, peak.Height);
            largestHeight = MathF.Max(largestHeight, peak.Height);

            float x = Slot.ChartX + MathF.Cos(heading) * Slot.RadiusMeters;
            float z = Slot.ChartZ + MathF.Sin(heading) * Slot.RadiusMeters;
            var coarse = RingWaveField.SampleSlotSurface(in Slot, x, z, 2f * Slot.HalfThicknessMeters);
            Assert.AreEqual(Slot.Strength * Slot.Height, coarse.Height, 1e-4f);
            Assert.AreEqual(1f, coarse.AmbientWaveGain);
        }
        Assert.IsTrue(largestOffset - smallestOffset > 4f);
        Assert.IsTrue(largestHeight - smallestHeight > 1.5f);
    }

    [DataTestMethod]
    [DataRow(0f, 1f)]
    [DataRow(94f, 17f)]
    [DataRow(350f, 70f)]
    public void BoundsContainTheEntireImpactAndRingSupport(float radius, float halfThickness)
    {
        var slot = Slot with { RadiusMeters = radius, HalfThicknessMeters = halfThickness };
        RingWaveField.ComputeBounds(in slot, out float minX, out float minZ, out float maxX, out float maxZ);
        Assert.IsTrue(maxX - slot.ChartX >= 28f && maxZ - slot.ChartZ >= 28f);
        (float X, float Z)[] exterior = [(minX - 0.01f, slot.ChartZ), (maxX + 0.01f, slot.ChartZ),
            (slot.ChartX, minZ - 0.01f), (slot.ChartX, maxZ + 0.01f)];
        foreach (var (x, z) in exterior)
            Assert.AreEqual(FlatSurface, RingWaveField.SampleSlotSurface(in slot, x, z, 0f));
        for (int i = 0; i < 72; i++)
        {
            float angle = MathF.Tau * i / 72f;
            for (int j = -24; j <= 15; j++)
            {
                var (x, z) = CrestRelativePoint(in slot, angle, j * 0.1f);
                var sample = RingWaveField.SampleSlotSurface(in slot, x, z, 0f);
                if (sample == FlatSurface) continue;
                Assert.IsTrue(x >= minX && x <= maxX && z >= minZ && z <= maxZ);
            }
        }
    }

    [TestMethod]
    public void FlowPushesOutwardOnEverySideAndDistinguishesTheTwoFaces()
    {
        RingWaveSlot[] slots = [Slot];
        foreach (float angle in new[] { 0f, 0.72f, 2.42f, 4.18f, 5.75f })
        {
            var (x, z) = CrestRelativePoint(in Slot, angle, 0f);
            var crest = RingWaveField.SampleFlow(slots, x, z);
            Assert.AreEqual(Slot.Id, crest.DominantId);
            Assert.AreEqual(MathF.Cos(angle), crest.OutwardDirX, 1e-5f);
            Assert.AreEqual(MathF.Sin(angle), crest.OutwardDirZ, 1e-5f);
            Assert.IsTrue(crest.VelocityX * crest.OutwardDirX + crest.VelocityZ * crest.OutwardDirZ > 2f);
            Assert.AreEqual(0f, crest.VelocityZ * crest.OutwardDirX - crest.VelocityX * crest.OutwardDirZ, 1e-5f);

            (x, z) = CrestRelativePoint(in Slot, angle, 0.24f);
            var front = RingWaveField.SampleFlow(slots, x, z);
            (x, z) = CrestRelativePoint(in Slot, angle, -0.58f);
            var back = RingWaveField.SampleFlow(slots, x, z);
            Assert.IsTrue(front.FrontFaceFactor > 0.5f);
            Assert.AreEqual(0f, front.BackSlopeFactor);
            Assert.IsTrue(back.BackSlopeFactor > 0.5f);
            Assert.AreEqual(0f, back.FrontFaceFactor);
            Assert.AreEqual(front.FrontFaceFactor * Slot.HazardSeverity, front.HazardSeverity, 1e-5f);
        }
    }

    [TestMethod]
    public void OverlappingSlotsAddHeightGradientsAndFlowWithDominantHazard()
    {
        var second = Slot with { Id = 8, Strength = 0.62f, HazardSeverity = 2.8f };
        var third = Slot with { Id = 9, RadiusMeters = Slot.RadiusMeters + 13f, Strength = 0.55f };
        RingWaveSlot[] slots = [Slot, second, third];
        var (x, z) = CrestRelativePoint(in Slot, 0.75f, 0.12f);
        var a = RingWaveField.SampleSlotSurface(in Slot, x, z, 0.25f);
        var b = RingWaveField.SampleSlotSurface(in second, x, z, 0.25f);
        var c = RingWaveField.SampleSlotSurface(in third, x, z, 0.25f);
        var combined = RingWaveField.SampleSurface(slots, x, z, 0.25f);
        Assert.AreEqual(a.Height + b.Height + c.Height, combined.Height);
        Assert.AreEqual(a.GradientX + b.GradientX + c.GradientX, combined.GradientX);
        Assert.AreEqual(a.GradientZ + b.GradientZ + c.GradientZ, combined.GradientZ);
        Assert.AreEqual(MathF.Max(a.AmbientWaveGain, MathF.Max(b.AmbientWaveGain, c.AmbientWaveGain)), combined.AmbientWaveGain);
        Assert.AreEqual(MathF.Max(a.CrestFactor, MathF.Max(b.CrestFactor, c.CrestFactor)), combined.CrestFactor);

        var fa = RingWaveField.SampleFlow([Slot], x, z);
        var fb = RingWaveField.SampleFlow([second], x, z);
        var fc = RingWaveField.SampleFlow([third], x, z);
        var flow = RingWaveField.SampleFlow(slots, x, z);
        Assert.AreEqual(fa.VelocityX + fb.VelocityX + fc.VelocityX, flow.VelocityX);
        Assert.AreEqual(fa.VelocityZ + fb.VelocityZ + fc.VelocityZ, flow.VelocityZ);
        Assert.AreEqual(second.Id, flow.DominantId);
        Assert.AreEqual(fb.HazardSeverity, flow.HazardSeverity);
    }

    [TestMethod]
    public void EmptyAndZeroStrengthSlotsAreNeutral()
    {
        var inactive = Slot with { Strength = 0f };
        Assert.AreEqual(FlatSurface, RingWaveField.SampleSurface([], Slot.ChartX, Slot.ChartZ, 0f));
        Assert.AreEqual(FlatSurface, RingWaveField.SampleSurface([inactive], Slot.ChartX, Slot.ChartZ, 0f));
        Assert.AreEqual(default, RingWaveField.SampleFlow([], Slot.ChartX, Slot.ChartZ));
        Assert.AreEqual(default, RingWaveField.SampleFlow([inactive], Slot.ChartX + Slot.RadiusMeters, Slot.ChartZ));
    }

    [TestMethod]
    public void RadialEnergySpreadsAndFadesToZeroAtMaximumRadius()
    {
        Assert.AreEqual(1f, RingWaveField.RadialAmplitudeDecay(0f, 25f, 260f));
        Assert.AreEqual(1f, RingWaveField.RadialAmplitudeDecay(25f, 25f, 260f));
        Assert.AreEqual(0.5f, RingWaveField.RadialAmplitudeDecay(100f, 25f, 260f));
        float last = 1f;
        for (int r = 26; r <= 260; r++)
        {
            float next = RingWaveField.RadialAmplitudeDecay(r, 25f, 260f);
            Assert.IsTrue(next >= 0f && next <= last);
            last = next;
        }
        Assert.AreEqual(0f, last);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => RingWaveField.RadialAmplitudeDecay(float.NaN, 25f, 260f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => RingWaveField.RadialAmplitudeDecay(5f, 0f, 260f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => RingWaveField.RadialAmplitudeDecay(5f, 25f, 25f));
    }

    private static readonly RingWaveSurfaceSample FlatSurface = new(0f, 0f, 0f, 1f, 0f);

    private static void Invalid(RingWaveSlot slot, string name) =>
        Assert.AreEqual(name, Assert.ThrowsException<ArgumentOutOfRangeException>(slot.Validate).ParamName);

    private static RingWaveSurfaceSample SurfaceAt(in RingWaveSlot slot, float angle, float u)
    {
        var (x, z) = CrestRelativePoint(in slot, angle, u);
        return RingWaveField.SampleSlotSurface(in slot, x, z, 0f);
    }

    private static (float X, float Z) CrestRelativePoint(in RingWaveSlot slot, float angle, float u)
    {
        float radius = slot.RadiusMeters + RingWaveField.SampleCrestRing(in slot, angle).RadiusOffset + u * slot.HalfThicknessMeters;
        return (slot.ChartX + MathF.Cos(angle) * radius, slot.ChartZ + MathF.Sin(angle) * radius);
    }

    private static float RadialSlope(RingWaveSurfaceSample sample, float angle) =>
        sample.GradientX * MathF.Cos(angle) + sample.GradientZ * MathF.Sin(angle);

    private static void AssertGradient(in RingWaveSlot slot, float x, float z, float gridSpan)
    {
        const float delta = 0.02f;
        var sample = RingWaveField.SampleSlotSurface(in slot, x, z, gridSpan);
        float left = RingWaveField.SampleSlotSurface(in slot, x - delta, z, gridSpan).Height;
        float right = RingWaveField.SampleSlotSurface(in slot, x + delta, z, gridSpan).Height;
        float near = RingWaveField.SampleSlotSurface(in slot, x, z - delta, gridSpan).Height;
        float far = RingWaveField.SampleSlotSurface(in slot, x, z + delta, gridSpan).Height;
        Assert.AreEqual((right - left) / ((x + delta) - (x - delta)), sample.GradientX, 0.005f);
        Assert.AreEqual((far - near) / ((z + delta) - (z - delta)), sample.GradientZ, 0.005f);
    }
}
