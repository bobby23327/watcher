using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Equipment;

namespace Watcher.Domain.Tests.Equipment;

[TestClass]
public sealed class SeaEquipmentResponseTests
{
    private enum Sea { Breeze, Storm }

    private static SeaEquipmentResponse Response(float exhaust) => new(
        new(new(0.25f, 0.75f), true, exhaust),
        new(new(1, 0), CalibrationDrive.Forward, true), false, new(0.6f, 0.1f));

    [TestMethod]
    public void DefinitionsCompileIntoIndependentImmutableEquipmentReadings()
    {
        var authored = new Dictionary<Sea, SeaEquipmentResponse> { [Sea.Breeze] = Response(1), [Sea.Storm] = Response(2) };
        var table = new SeaEquipmentTable<Sea>(authored);
        authored[Sea.Storm] = Response(0);
        var result = table.For(Sea.Storm);
        Assert.AreEqual(2f, result.Harbour.ExhaustRate);
        Assert.AreEqual(16.5f, result.Harbour.Rigging.At(3, 21));
        Assert.AreEqual(3f, result.Needle.Cups.At(3, 21));
        Assert.AreEqual(new Vector2(0.6f, 0.1f), result.Atmosphere);
        Assert.IsTrue(result.Harbour.SaltDeposits && !result.MirrorSalt);
    }

    [TestMethod]
    public void CalibrationDriveStopsVibratingBeforeReverseMotionBegins()
    {
        var drive = new NeedleResponse(default, CalibrationDrive.StallThenReverse, true);
        Assert.AreEqual((0f, true), drive.GearAt(2, 2.8f, 0.42f));
        Assert.AreEqual((0f, false), drive.GearAt(2.8f, 2.8f, 0.42f));
        Assert.AreEqual((-0.42f, false), drive.GearAt(3, 2.8f, 0.42f));
        var forward = new NeedleResponse(default, CalibrationDrive.Forward, false);
        Assert.AreEqual((1f, false), forward.GearAt(3, 2.8f, 0.42f));
    }

    [TestMethod]
    public void MissingDuplicateAndInvalidDefinitionsAreRejected()
    {
        var item = new KeyValuePair<Sea, SeaEquipmentResponse>(Sea.Breeze, Response(1));
        Assert.ThrowsException<ArgumentException>(() => new SeaEquipmentTable<Sea>([item]));
        Assert.ThrowsException<ArgumentException>(() => new SeaEquipmentTable<Sea>([item, item]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => Response(-1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new WindMotion(float.NaN, 1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            new SeaEquipmentResponse(default, default, false, new(float.NaN, 0)));
    }
}
