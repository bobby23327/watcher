using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Environment;

namespace Watcher.Domain.Tests;

[TestClass]
public class StoryTimelineTests
{
    [TestMethod]
    public void CompletionContinuesAtTheHeldHourAndPhaseAcrossBothWraps()
    {
        var timeline = new StoryTimeline();
        var simulation = new IslandTime(12, Math.Tau - 0.1d);
        int releases = 0;
        using var hold = timeline.BeginHold(simulation, 0, () => simulation, () => releases++);
        var frozen = timeline.Read(simulation);
        simulation = new(23, Math.Tau - 0.05d);
        Assert.AreEqual(frozen, timeline.Read(simulation));
        Assert.AreEqual(simulation, timeline.ReadRunning(simulation));
        hold.Complete();
        Assert.AreEqual(frozen, timeline.Read(simulation));
        simulation = new(0.25d, 0.1d);
        Assert.AreEqual(1.25d, timeline.Read(simulation).Hour, 1e-12);
        Assert.AreEqual(0.05d, timeline.Read(simulation).LunarPhase, 1e-12);
        Assert.AreEqual(1, releases);
    }

    [TestMethod]
    public void CancellationRestoresTheRunningStoryAndStaleHandlesCannotReleaseAnotherEvent()
    {
        var timeline = new StoryTimeline();
        var simulation = new IslandTime(12, 2d);
        timeline.Restore(simulation, new IslandTime(23, 1d));
        var other = new StoryTimeline();
        using var first = timeline.BeginHold(simulation, 0, () => simulation, () => { });
        Assert.ThrowsException<InvalidOperationException>(() => timeline.BeginHold(simulation, 2, () => simulation, () => { }));
        Assert.AreEqual(simulation, other.Read(simulation));
        simulation = new(14, 3d);
        first.Cancel();
        Assert.AreEqual(new IslandTime(1, 2d), timeline.Read(simulation));
        using var second = timeline.BeginHold(simulation, 8, () => simulation, () => { });
        first.Complete();
        Assert.IsTrue(second.IsActive);
        timeline.DiscardHold();
        Assert.IsFalse(second.IsActive);
        Assert.AreEqual(new IslandTime(1, 2d), timeline.Read(simulation));
    }

    [TestMethod]
    public void InvalidTimesFailAndAnOldSaveFollowsSimulation()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new IslandTime(24, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new IslandTime(0, double.NaN));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new IslandTime(0, Math.Tau));
        var timeline = new StoryTimeline();
        var simulation = new IslandTime(16, 2d);
        timeline.Restore(simulation, null);
        Assert.AreEqual(simulation, timeline.Read(simulation));
    }
}
