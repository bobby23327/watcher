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
        var restored = new WeatherTimeline([first, second], 37);
        restored.Restore(before, clock.Elapsed, _ => { }, clock.CaptureContinuation());
        restored.NextAutomatic();
        Assert.AreEqual(refused, restored.Stage);
        clock.Preparing -= Reject;
        clock.NextAutomatic();
        Assert.AreEqual(refused, clock.Stage);
    }

    [DataTestMethod]
    [DataRow(17)]
    [DataRow(37)]
    public void AutomaticContinuationPreservesProgramChoicesAndStageSeeds(int seed)
    {
        WeatherProgramDefinition[] catalog = [new([3, 4]), new([5, 6]), new([7, 8])];
        var original = new WeatherTimeline(catalog, seed);
        var random = new Random(seed);
        int lastIndex = -1;
        for (int i = 0; i < 5; i++)
        {
            int index = i == 0 ? 0 : random.Next(catalog.Length - 1);
            if (i > 0 && index >= lastIndex) index++;
            original.NextAutomatic();
            Assert.AreEqual(new WeatherStageStart(catalog[index], 0, PlaybackMode.Automatic, random.Next()), original.Stage);
            lastIndex = index;
        }
        double firstDuration = original.Stage.Program.DurationAt(0);
        original.Advance(firstDuration + 1.75, _ => { });
        var continuation = original.CaptureContinuation();
        Assert.AreEqual(new WeatherTimelineContinuation(9, lastIndex), continuation);

        var restored = new WeatherTimeline(catalog, seed);
        restored.NextAutomatic();
        var slices = new List<double>();
        restored.Restore(original.Stage, original.Elapsed, slices.Add, continuation);
        CollectionAssert.AreEqual(new[] { firstDuration, 1.75 }, slices);
        Assert.AreEqual(original.Stage, restored.Stage);
        Assert.AreEqual(original.Elapsed, restored.Elapsed);
        AssertFutureAutomaticChoicesMatch(original, restored);
    }

    [TestMethod]
    public void DirectedContinuationKeepsThePreviousAutomaticIndexAndSelectorDrawCount()
    {
        WeatherProgramDefinition[] catalog = [new([3]), new([5]), new([7])];
        var directed = new WeatherProgramDefinition([4], ProgramCompletion.HoldFinalStage);
        static int? Choose(int previousIndex, int _) => previousIndex == 0 ? 2 : null;
        var original = new WeatherTimeline(catalog, 17, Choose);
        original.NextAutomatic();
        original.NextAutomatic();
        original.Play(directed, PlaybackMode.Directed);
        original.Advance(12, _ => { });
        var continuation = original.CaptureContinuation();
        Assert.AreEqual(new WeatherTimelineContinuation(2, 2), continuation);

        var restored = new WeatherTimeline(catalog, 17, Choose);
        restored.Restore(original.Stage, original.Elapsed, _ => { }, continuation);
        Assert.AreEqual(12d, restored.Elapsed);
        AssertFutureAutomaticChoicesMatch(original, restored);
    }

    [TestMethod]
    public void RestorePreflightRejectsCatalogMismatchAndSharesDurationAndModeRules()
    {
        var program = new WeatherProgramDefinition([2, 4]);
        var outsideCatalog = new WeatherProgramDefinition([2, 4]);
        var held = new WeatherProgramDefinition([2, 4], ProgramCompletion.HoldFinalStage);
        var clock = new WeatherTimeline([program], 17);
        clock.NextAutomatic();
        var before = clock.Stage;
        var continuation = clock.CaptureContinuation();
        clock.Preparing += _ => Assert.Fail("Preflight must leave the timeline untouched.");
        var foreignStage = before with { Program = outsideCatalog };
        Assert.IsFalse(clock.CanRestore(foreignStage, 0, out string? error));
        StringAssert.Contains(error!, "not in the catalog");
        Assert.ThrowsException<ArgumentException>(() => clock.Restore(foreignStage, 0, _ => { }));

        Assert.IsFalse(clock.CanRestore(default, 0, out _));
        Assert.IsFalse(clock.CanRestore(before with { Mode = PlaybackMode.Preview }, 0, out _));
        Assert.IsFalse(clock.CanRestore(before with { Index = 2 }, 0, out _));
        Assert.IsFalse(clock.CanRestore(before, 2.01, out _));
        Assert.IsFalse(clock.CanRestore(before, double.NaN, out _));
        Assert.IsTrue(clock.CanRestore(before, 2, out error));
        Assert.IsNull(error);
        Assert.IsTrue(clock.CanRestore(new(held, 1, PlaybackMode.Directed, 17), 60, out _));
        Assert.AreEqual(before, clock.Stage);
        Assert.AreEqual(0d, clock.Elapsed);
        Assert.AreEqual(continuation, clock.CaptureContinuation());
    }

    private static void AssertFutureAutomaticChoicesMatch(WeatherTimeline original, WeatherTimeline restored)
    {
        for (int i = 0; i < 20; i++)
        {
            original.NextAutomatic();
            restored.NextAutomatic();
            Assert.AreEqual(original.Stage, restored.Stage);
            Assert.AreEqual(original.CaptureContinuation(), restored.CaptureContinuation());
        }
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
