using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Weather;

namespace Watcher.Domain.Tests.Weather;

[TestClass]
public sealed class WeatherTimelineTests
{
    [TestMethod]
    public void PreviewReadsCopiedDurationsAndHoldsTheFinalStage()
    {
        double[] durations = [2, 4];
        var preview = new WeatherProgramDefinition(durations, ProgramCompletion.HoldFinalStage);
        var clock = new WeatherTimeline([preview], 17);
        durations[0] = 90;
        clock.Play(preview, PlaybackMode.Preview);
        List<double> slices = [];
        clock.Advance(1000, slices.Add);
        CollectionAssert.AreEqual(new double[] { 2, 998 }, slices);
        Assert.AreEqual(1, clock.Stage.Index);
        Assert.AreEqual(998d, clock.Elapsed);
    }

    [TestMethod]
    public void InvalidStageLeavesTheOldProgramAndRetriesTheSameAutomaticChoice()
    {
        var first = new WeatherProgramDefinition([3]);
        var second = new WeatherProgramDefinition([8]);
        var clock = new WeatherTimeline([first, second], 37);
        clock.NextAutomatic();
        var before = clock.Stage;
        WeatherStageStart refused = default;
        void Reject(WeatherStageStart next) { refused = next; throw new ArgumentException(); }
        clock.Preparing += Reject;
        Assert.ThrowsException<ArgumentException>(() => clock.NextAutomatic());
        Assert.AreEqual(before, clock.Stage);
        clock.Preparing -= Reject;
        clock.NextAutomatic();
        Assert.AreEqual(refused, clock.Stage);
    }

    [TestMethod]
    public void TakeoverDuringSliceReceivesUnspentTime()
    {
        var directed = new WeatherProgramDefinition([2, 3]);
        var preview = new WeatherProgramDefinition([1], ProgramCompletion.HoldFinalStage);
        var clock = new WeatherTimeline([directed], 17);
        clock.Play(directed, PlaybackMode.Directed);
        clock.Advance(9, _ =>
        {
            if (clock.Stage.Program == directed) clock.Play(preview, PlaybackMode.Preview);
        });
        Assert.AreSame(preview, clock.Stage.Program);
        Assert.AreEqual(7d, clock.Elapsed);
    }
}
