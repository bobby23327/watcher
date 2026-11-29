using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Acoustics;

namespace Watcher.Domain.Tests.Acoustics;

[TestClass]
public sealed class AcousticWavefrontTests
{
    [TestMethod]
    public void LightningTakesTwoEnvironmentSecondsAcrossARebase()
    {
        var waves = new AcousticWavefronts(4, 18_000);
        AcousticPoint source = new(23_000, 4, -13_000);
        AcousticPoint listener = new(23_686, 4, -13_000);
        Span<AcousticArrival> arrivals = stackalloc AcousticArrival[1];
        Assert.IsTrue(waves.TryAdd(source, 7, started: 12));
        Assert.AreEqual(0, waves.Collect(13.9, listener, arrivals));
        Assert.AreEqual(0, waves.Collect(13.9, listener, arrivals), "A paused environment must not advance the wave.");

        const double originAfterShift = 24_024;
        const double listenerAfterShift = -338;
        listener = listener with { X = originAfterShift + listenerAfterShift };
        Assert.AreEqual(1, waves.Collect(14, listener, arrivals));
        Assert.AreEqual(new AcousticArrival(source, 7, 686), arrivals[0]);
        Assert.AreEqual(0, waves.PendingCount);
    }

    [TestMethod]
    public void SmallOutputBufferRetainsDistanceAtArrivalAndEnqueueOrder()
    {
        var waves = new AcousticWavefronts(3, 1000);
        AcousticPoint listener = new(0, 0, 0);
        Assert.IsTrue(waves.TryAdd(new(210, 0, 0), 1, 0));
        Assert.IsTrue(waves.TryAdd(new(60, 80, 0), 2, 0));
        Assert.IsTrue(waves.TryAdd(new(500, 0, 0), 3, 0));
        Span<AcousticArrival> arrivals = stackalloc AcousticArrival[1];

        Assert.AreEqual(1, waves.Collect(1, listener, arrivals));
        Assert.AreEqual(1, arrivals[0].Sequence);
        Assert.AreEqual(2, waves.PendingCount);
        Assert.AreEqual(1, waves.Collect(4, null, arrivals));
        Assert.AreEqual(2, arrivals[0].Sequence);
        Assert.AreEqual(100d, arrivals[0].Distance);
        Assert.AreEqual(0, waves.PendingCount, "The third wave expired without reaching a listener.");
    }

    [TestMethod]
    public void AudibleBoundaryAndSequenceRejectionRemainConsistentWhenFull()
    {
        var waves = new AcousticWavefronts(1, 343);
        AcousticPoint source = new(0, 0, 0);
        Span<AcousticArrival> arrivals = stackalloc AcousticArrival[1];
        Assert.IsTrue(waves.TryAdd(source, 5, 0));
        Assert.IsFalse(waves.TryAdd(source, 6, 0));
        Assert.AreEqual(1, waves.Collect(1, new AcousticPoint(343, 0, 0), arrivals));
        Assert.IsFalse(waves.TryAdd(source, 5, 1));
        Assert.IsTrue(waves.TryAdd(source, 6, 1), "A full queue must not consume the rejected sequence.");
        Assert.AreEqual(0, waves.Collect(2, new AcousticPoint(343.01, 0, 0), arrivals));
        Assert.AreEqual(0, waves.PendingCount);

        waves.Clear();
        Assert.IsTrue(waves.TryAdd(source, 5, 0));
        Assert.AreEqual(1, waves.Collect(0, source, arrivals));
    }

    [TestMethod]
    public void NonfinitePositionsAndRegressingClockFailImmediately()
    {
        var waves = new AcousticWavefronts(1, 343);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new AcousticWavefronts(0, 343));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => waves.TryAdd(new(0, double.NaN, 0), 0, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => waves.TryAdd(default, 0, double.PositiveInfinity));
        Assert.AreEqual(0, waves.Collect(1, null, Span<AcousticArrival>.Empty));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => waves.Collect(0, default, Span<AcousticArrival>.Empty));
    }
}
