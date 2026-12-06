using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class OffshoreRiseFieldTests
{
    [TestMethod]
    public void TransitionWidthExpandsAdaptivelyAndCapsMaximumSlope()
    {
        var field = new OffshoreRiseField([OffshoreRiseZone.Capsule(0f, 0f, 30f, 0f, 50f)]);
        float[] rises = [1f, 6f, 12f, 24f, 40f, 60f];

        float previousWidth = 0f;
        foreach (float rise in rises)
        {
            float width = OffshoreRiseField.TransitionWidthMeters(rise);
            Assert.IsTrue(width >= OffshoreRiseField.MinTransitionWidthMeters, $"Width {width} dropped below minimum.");
            Assert.IsTrue(width >= previousWidth, $"Width shrank from {previousWidth} to {width} at rise={rise}.");
            previousWidth = width;

            float peakSlope = 0f;
            for (int step = 0; step <= 200; step++)
            {
                float x = 80f + width * step / 200f;
                var sample = field.SampleHeightAndGradient(x, 0f, rise);
                float slope = MathF.Sqrt(sample.GradientX * sample.GradientX + sample.GradientZ * sample.GradientZ);
                peakSlope = MathF.Max(peakSlope, slope);
            }

            Assert.IsTrue(peakSlope <= OffshoreRiseField.MaxSlopeTan + 1e-4f,
                $"Slope {peakSlope} exceeded cap {OffshoreRiseField.MaxSlopeTan} at rise={rise}m (width={width}m).");
            if (rise >= 12f)
            {
                Assert.AreEqual(OffshoreRiseField.MaxSlopeTan, peakSlope, 5e-4f,
                    $"Adaptive ramp at rise={rise}m should realize the target slope cap.");
            }
        }
    }

    [TestMethod]
    public void ProtectedIslandAndRotatedMegastructureStayZeroWhileUnprotectedReefRisesFully()
    {
        var island = OffshoreRiseZone.Capsule(0f, 0f, 40f, 0f, 80f);
        var structure = OffshoreRiseZone.OrientedBox(1200f, 400f, 0.72f, 220f, 37f, 24f);
        var field = new OffshoreRiseField([island, structure]);
        const float rise = 24f;

        // Inside island and on its guard boundary -> strictly zero height and slope.
        var atIsland = field.SampleHeightAndGradient(30f, 40f, rise);
        Assert.AreEqual(0f, atIsland.Height, 1e-6f);
        Assert.AreEqual(0f, atIsland.GradientX, 1e-6f);
        Assert.AreEqual(0f, atIsland.GradientZ, 1e-6f);

        // Inside rotated megastructure OBB (along its rotated major axis) -> strictly zero.
        float cos = MathF.Cos(-0.72f), sin = MathF.Sin(-0.72f);
        float tipX = 1200f + 210f * cos;
        float tipZ = 400f + 210f * sin;
        var atBridgeTip = field.SampleHeightAndGradient(tipX, tipZ, rise);
        Assert.AreEqual(0f, atBridgeTip.Height, 1e-6f);

        // Far open sea / unprotected reef location -> full rise height, flat zero gradient.
        var atReef = field.SampleHeightAndGradient(-2400f, 1800f, rise);
        Assert.AreEqual(rise, atReef.Height, 1e-6f);
        Assert.AreEqual(0f, atReef.GradientX, 1e-6f);
        Assert.AreEqual(0f, atReef.GradientZ, 1e-6f);
    }

    [TestMethod]
    public void AnalyticGradientMatchesFiniteDifferenceAcrossRotatedBoxAndSmoothJoin()
    {
        var island = OffshoreRiseZone.Capsule(0f, 0f, 20f, 0f, 70f);
        var structure = OffshoreRiseZone.OrientedBox(340f, 90f, -1.15f, 95f, 42f, 24f);
        var field = new OffshoreRiseField([island, structure]);
        const float rise = 30f;
        const float eps = 0.05f;

        (float X, float Z)[] probes =
        [
            (150f, 30f),
            (210f, 45f),
            (185f, 110f),
            (470f, 180f),
            (310f, -120f),
        ];

        foreach (var (x, z) in probes)
        {
            var analytic = field.SampleHeightAndGradient(x, z, rise);
            float fdX = (field.SampleHeight(x + eps, z, rise) - field.SampleHeight(x - eps, z, rise)) / (2f * eps);
            float fdZ = (field.SampleHeight(x, z + eps, rise) - field.SampleHeight(x, z - eps, rise)) / (2f * eps);
            Assert.AreEqual(fdX, analytic.GradientX, 5e-4f, $"dH/dx mismatch at ({x}, {z}).");
            Assert.AreEqual(fdZ, analytic.GradientZ, 5e-4f, $"dH/dz mismatch at ({x}, {z}).");
        }
    }

    [TestMethod]
    public void ZeroRiseShortCircuitsAndInvalidInputsThrow()
    {
        var field = new OffshoreRiseField([OffshoreRiseZone.Capsule(0f, 0f, 0f, 0f, 50f)]);
        Assert.AreEqual(OffshoreRiseSample.Zero, field.SampleHeightAndGradient(5000f, 5000f, 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => field.SampleHeightAndGradient(0f, 0f, -1f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => field.SampleHeightAndGradient(float.NaN, 0f, 10f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => OffshoreRiseZone.Capsule(0f, 0f, 0f, 0f, 0f));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => OffshoreRiseZone.OrientedBox(0f, 0f, 0f, -1f, 5f, 10f));
    }
}
