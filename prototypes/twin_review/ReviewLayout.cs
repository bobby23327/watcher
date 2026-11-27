using Godot;
using System;
using System.Linq;
using System.Text.Json;
using GDictionary = Godot.Collections.Dictionary;

public partial class ReviewLayout : RefCounted
{
    private const float MaxPathGrade = 0.52f;
    private const float MaxSummitGrade = 0.50f;
    private const float SurveyTolerance = 0.15f;
    private const float MinimumTowerApproachRadius = 7f;
    private const float MaximumTowerApproachRadius = 9f;
    private const int MinRingVertices = 3;
    private static readonly string[] PointKeys =
        ["tower", "needle", "berth", "sea_eye", "sea_target", "port_target", "bridge_target"];

    public GDictionary Read(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read)
            ?? throw new InvalidOperationException($"Cannot read {path}: {FileAccess.GetOpenError()}.");
        using var document = JsonDocument.Parse(file.GetAsText());
        var root = document.RootElement;
        var layout = new GDictionary { ["title"] = root.GetProperty("title").GetString() };
        foreach (string key in PointKeys)
            layout[key] = ReadVector(root.GetProperty(key));
        layout["route"] = ReadPath(root.GetProperty("route"), MaxPathGrade);
        layout["boat_route"] = ReadPath(root.GetProperty("boat_route"));
        layout["cave_route"] = ReadPath(root.GetProperty("cave_route"), MaxPathGrade);
        layout["summit_route"] = ReadPath(root.GetProperty("summit_route"), MaxSummitGrade);
        var route = layout["route"].AsVector3Array();
        int bridge = root.GetProperty("bridge_index").GetInt32();
        if (bridge < 1 || bridge >= route.Length - 2)
            throw new FormatException($"Bridge must span an interior edge in {path}.");
        ValidateSummit(layout["summit_route"].AsVector3Array(), route, bridge, layout["tower"].AsVector3());
        layout["bridge_index"] = bridge;
        var rocks = ReadRocks(root.GetProperty("rocks"));
        if (root.TryGetProperty("erosion_mesh", out var source))
            ErodedRockMeshes.Bind(source.GetString(), rocks);
        layout["rocks"] = rocks;
        return layout;
    }

    private static void ValidateSummit(Vector3[] summit, Vector3[] main, int bridge, Vector3 tower)
    {
        bool joinsMainland = Enumerable.Range(0, bridge)
            .Select(i => Geometry3D.GetClosestPointToSegment(summit[0], main[i], main[i + 1]))
            .Any(point => point.DistanceTo(summit[0]) <= SurveyTolerance);
        if (!joinsMainland)
            throw new FormatException($"Summit branch {summit[0]} must begin on the mainland patrol route.");
        var offset = summit[^1] - tower;
        float radius = new Vector2(offset.X, offset.Z).Length();
        if (Mathf.Abs(offset.Y) > SurveyTolerance
            || radius < MinimumTowerApproachRadius - SurveyTolerance
            || radius > MaximumTowerApproachRadius + SurveyTolerance)
            throw new FormatException($"Summit landing {summit[^1]} must meet the lighthouse grade 7–9 m from its axis.");
    }

    private static Godot.Collections.Array<GDictionary> ReadRocks(JsonElement definitions)
    {
        var rocks = new Godot.Collections.Array<GDictionary>();
        var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in definitions.EnumerateArray())
        {
            string name = definition.GetProperty("name").GetString();
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name))
                throw new FormatException($"Empty or duplicate rock name: {name}.");
            var rings = new Godot.Collections.Array<Vector3[]>();
            foreach (var section in definition.GetProperty("rings").EnumerateArray())
                rings.Add(section.EnumerateArray().Select(ReadVector).ToArray());
            if (rings.Count < 2 || rings[0].Length < MinRingVertices || rings.Any(r => r.Length != rings[0].Length))
                throw new FormatException($"Incompatible geological sections on {name}.");
            rocks.Add(new() { ["name"] = name, ["rings"] = rings });
        }
        if (rocks.Count == 0) throw new FormatException("Island geometry is empty.");
        return rocks;
    }

    private static Vector3[] ReadPath(JsonElement definition, float maxGrade = float.PositiveInfinity)
    {
        var points = definition.EnumerateArray().Select(ReadVector).ToArray();
        if (points.Length < 2) throw new FormatException("A route needs at least two survey points.");
        for (int i = 1; i < points.Length; i++)
        {
            var delta = points[i] - points[i - 1];
            float run = new Vector2(delta.X, delta.Z).Length();
            if (Mathf.IsZeroApprox(run) || Mathf.Abs(delta.Y) > maxGrade * run)
                throw new FormatException($"Unusable route edge at {points[i - 1]} to {points[i]}.");
        }
        return points;
    }

    private static Vector3 ReadVector(JsonElement tuple)
    {
        if (tuple.GetArrayLength() != 3) throw new FormatException("Survey points require x, y and z.");
        var point = new Vector3(tuple[0].GetSingle(), tuple[1].GetSingle(), tuple[2].GetSingle());
        if (!point.IsFinite()) throw new FormatException("Survey point must be finite.");
        return point;
    }
}
