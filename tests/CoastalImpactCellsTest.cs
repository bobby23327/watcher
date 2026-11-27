using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalImpactCellsTest : AsyncSceneTest
{
    private const float TideM = 18f;
    private static readonly Vector2 Pile = new(80, -64);
    private static readonly Vector2 Wall = new(94, -84);
    private static readonly Vector2 SandScarp = new(-19.6f, 23.58f);
    private static readonly Vector2 CoveBasalt = new(-18.923f, 29.603f);

    protected override Task RunTest()
    {
        var bed = CoastTestSurvey.LoadSouthBay();
        var edges = new List<(Vector2, Vector2)>();
        AddRectangle(edges, Pile, Vector2.One * 0.32f);
        AddRectangle(edges, Wall, new Vector2(8, 1));
        var coast = CoastalImpactCells.Build(bed, TideM, []);
        var result = CoastalImpactCells.Build(bed, TideM, edges);
        CheckTerrain(coast, bed);
        CheckIslets(coast);
        CheckBarriers(result);
        edges.Reverse();
        Require(result.SequenceEqual(CoastalImpactCells.Build(bed, TideM, edges)), "Mesh order changed emitter assignments.");
        Require(result.All(c => bed.SampleWaterColumn(c.Position, TideM).X > 0), "A candidate sits on dry terrain.");
        var texels = result.Select(c => (c.Position + Vector2.One * CoastalImpactCells.HalfExtentMeters).Floor());
        Require(texels.Distinct().Count() == result.Length, "Multiple GPU writers share an event texel.");
        CheckJetty(bed);
        GD.Print($"Shore contact cells: {coast.Length} terrain, {result.Length - coast.Length} synthetic harbour.");
        Quit();
        return Task.CompletedTask;
    }

    private void CheckJetty(CoastalBathymetry bed)
    {
        var station = new Node3D();
        var ocean = new Node3D();
        var jetty = GD.Load<PackedScene>("res://world/harbour/supply_jetty.tscn").Instantiate<Node3D>();
        jetty.Position = new Vector3(2, 2, 21);
        station.AddChild(jetty);
        station.AddChild(ocean);
        Root.AddChild(station);
        var geometry = new WaveBarrierGeometry(station, ocean, bed);
        var cells = CoastalImpactCells.Build(bed, TideM, geometry.WaterlineAt(TideM));
        int piles = cells.Count(c => c.Kind == CoastalImpactKind.Pile);
        Require(piles > 0, "The island's timber bents produced no pile contacts.");
        GD.Print($"Supply jetty pile contacts: {piles}.");
        geometry.Shutdown();
        station.Free();
    }

    private static void CheckTerrain(CoastalImpactCell[] coast, CoastalBathymetry bed)
    {
        Require(coast.Any(c => c.Position.DistanceTo(CoveBasalt) < 1 && c.Kind == CoastalImpactKind.Rock),
            "The basalt outcrop at the western beach edge should make a plume.");
        var sand = coast.Where(c => c.Position.DistanceTo(SandScarp) < 2.5f).ToArray();
        Require(sand.Length > 0 && sand.All(c => c.Kind == CoastalImpactKind.Beach),
            "The steep, soft sand scarp on the western beach should receive only swash.");
        Require(coast.All(c => c.Outward.IsNormalized()), "A coast normal is not unit length.");
        int facingSea = coast.Count(c => bed.SampleWaterColumn(c.Position + c.Outward, TideM).X >
            bed.SampleWaterColumn(c.Position - c.Outward, TideM).X);
        Require(facingSea >= coast.Length * 0.95f, "Depth gradients face inland.");
    }

    private static void CheckBarriers(CoastalImpactCell[] result)
    {
        Require(result.Count(c => c.Kind == CoastalImpactKind.Pile && c.Position.DistanceTo(Pile) < 1) == 1,
            "A sub-texel pile needs one wraparound event.");
        var wall = result.Where(c => c.Position.DistanceTo(Wall) < 10f).ToArray();
        Require(wall.Length > 3 && wall.All(c => c.Kind == CoastalImpactKind.Rock), "The long wall was lost or treated as piles.");
        Require(wall.All(c => (c.Position - Wall).Dot(c.Outward) > 0), "A wall normal faces the solid interior.");
        Require(wall.Any(c => c.Outward.Y > 0.9f) && wall.Any(c => c.Outward.Y < -0.9f), "One face of the wall is missing.");
    }

    private static void CheckIslets(CoastalImpactCell[] coast)
    {
        var outcrops = coast.Where(c => c.IsletCenter.HasValue).ToArray();
        Require(outcrops.Any(c => c.IsletCenter.Value.Length() < 40f), "No foreground talus has a wraparound breaker.");
        Require(outcrops.All(c => c.Kind == CoastalImpactKind.Rock), "Only isolated bedrock can seed a rock ring.");
        Require(outcrops.Select(c => c.IsletCenter).Distinct().Count() == outcrops.Length, "Two emitters share a compact rock.");
        using var footprints = CoastalImpactFootprints.Bake(outcrops);
        foreach (var c in outcrops)
        {
            var source = (Vector2I)(c.Position + Vector2.One * CoastalImpactCells.HalfExtentMeters).Floor();
            var pixel = footprints.GetPixelv(source);
            var delta = (new Vector2(pixel.B, pixel.A) * 2 - Vector2.One) * 8;
            var decoded = (Vector2)source + Vector2.One * (0.5f - CoastalImpactCells.HalfExtentMeters) - delta;
            Require(decoded.DistanceTo(c.IsletCenter.Value) < 0.05f, "Fragment ring centre diverges from the surveyed rock.");
        }
        GD.Print($"Wraparound rocks at production tide: {outcrops.Length}; first centre {outcrops[0].IsletCenter}.");
    }

    private static void AddRectangle(List<(Vector2, Vector2)> edges, Vector2 origin, Vector2 halfSize)
    {
        Vector2[] corners = [origin - halfSize, origin + halfSize * new Vector2(1, -1),
            origin + halfSize, origin + halfSize * new Vector2(-1, 1)];
        for (int i = 0; i < corners.Length; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Length];
            var midpoint = (a + b) * 0.5f;
            edges.Add((a, midpoint));
            edges.Add((b, midpoint));
        }
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
