using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Routes;

namespace Watcher.Domain.Tests.Routes;

[TestClass]
public sealed class RoutePlanTests
{
    private static readonly JunctionId Gate = new("fork");
    private static readonly Vector3 Old = new(1, 2, 3);
    private static readonly Vector3 Moved = new(9, 2, 3);

    private static JunctionSurvey Survey(Vector3 point) =>
        new(new Dictionary<JunctionId, Vector3> { [Gate] = point }, [], 1, 1, 0.5f);

    private static RoutePlan Compile(string station, Vector3[] samples, Dictionary<int, JunctionId> stops,
        JunctionSurvey survey, RouteTermination end = RouteTermination.Open, Vector3[]? cut = null) =>
        new(station, samples, stops, cut ?? [], survey, end, 1, 2, 42);

    [TestMethod]
    public void RelocatingTheSurveyMovesBothRouteAndOpening()
    {
        var original = Compile("a", [Vector3.Zero, Vector3.UnitX], new() { [1] = Gate }, Survey(Old));
        var relocated = Compile("a", [Vector3.Zero, Vector3.UnitX], new() { [1] = Gate }, Survey(Moved));
        Assert.AreEqual(Old, original.WalkingLine[1]);
        Assert.AreEqual(Moved, relocated.WalkingLine[1]);
        Assert.IsTrue(original.Clearance.IsOpen(Old, Old));
        Assert.IsFalse(original.Clearance.IsOpen(Moved, Moved));
        Assert.IsFalse(relocated.Clearance.IsOpen(Old, Old));
        Assert.IsTrue(relocated.Clearance.IsOpen(Moved, Moved));
    }

    [TestMethod]
    public void EndpointJunctionsAndSillsAreIndependentOfRouteNames()
    {
        var stops = new Dictionary<int, JunctionId> { [0] = Gate, [2] = Gate };
        Vector3[] locals = [Vector3.Zero];
        var a = Compile("name-a", locals, stops, Survey(Old), RouteTermination.StationSill);
        var b = Compile("name-b", locals, stops, Survey(Old), RouteTermination.StationSill);
        Assert.AreEqual(new SillApproach(Vector3.Zero, Old), a.Sill);
        Assert.AreEqual(a.Sill, b.Sill);
        Assert.IsNull(Compile("name-a", locals, stops, Survey(Old)).Sill);
        CollectionAssert.AreEqual(new[] { Old, Vector3.Zero, Old }, new List<Vector3>(a.WalkingLine));
    }

    [TestMethod]
    public void ACompiledRouteOwnsItsSurveyAndRetainedCut()
    {
        Vector3[] points = [Vector3.Zero, Vector3.UnitX];
        Vector3[] cut = [Vector3.UnitZ, Vector3.One];
        var plan = Compile("route", points, new(), Survey(Old), cut: cut);
        points[0] = Moved;
        cut[0] = Moved;
        Assert.AreEqual(Vector3.Zero, plan.WalkingLine[0]);
        Assert.AreEqual(Vector3.UnitZ, plan.ExcavationLine[0]);
    }

    [TestMethod]
    public void InvalidStopsAndSurveysFailAtCompilation()
    {
        var survey = Survey(Old);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => Compile("route", [Old], new() { [-1] = Gate }, survey));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => Compile("route", [Old], new() { [2] = Gate }, survey));
        Assert.ThrowsException<KeyNotFoundException>(() => Compile("route", [Old], new() { [1] = new("missing") }, survey));
        Assert.ThrowsException<ArgumentException>(() => Compile("route", [Old, Old + Vector3.UnitY], new(), survey));
        Assert.ThrowsException<ArgumentException>(() => new JunctionId(" "));
    }
}
