using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal readonly record struct TerrainLayoutLocation(string Id, string Title, Transform3D View);

[GlobalClass]
public partial class TerrainLayout : Resource
{
    [Export(PropertyHint.File, "*.json")] public string SourceFile { get; set; } = "";

    internal IReadOnlyList<TerrainLayoutLocation> ReadLocations()
    {
        using var document = OpenDocument(SourceFile);
        var root = document.RootElement;
        if (!root.TryGetProperty("debug_locations", out var entries)) return [];
        var routes = new Dictionary<string, Vector3[]>(StringComparer.Ordinal);
        var locations = new List<TerrainLayoutLocation>();
        foreach (var entry in entries.EnumerateArray())
        {
            string route = entry.GetProperty("route").GetString();
            ArgumentException.ThrowIfNullOrWhiteSpace(route);
            if (!routes.TryGetValue(route, out var points))
                routes.Add(route, points = ReadPath(root.GetProperty(route)));
            locations.Add(ReadLocation(entry, points));
        }
        return locations;
    }

    private TerrainLayoutLocation ReadLocation(JsonElement entry, Vector3[] route)
    {
        string id = entry.GetProperty("id").GetString();
        string title = entry.GetProperty("title").GetString();
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        int point = entry.GetProperty("point").GetInt32();
        if (point < 0 || point >= route.Length)
            throw new FormatException($"Terrain location '{id}' has no route point {point} in {SourceFile}.");
        int edge = Math.Min(point, route.Length - 2);
        var facing = (route[edge + 1] - route[edge]).Slide(Vector3.Up);
        return new(id, title, new(Basis.LookingAt(facing), route[point] + Vector3.Up * SurveyWalker.EyeHeight));
    }

    internal static JsonDocument OpenDocument(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read)
            ?? throw new InvalidOperationException($"Cannot read {path}: {FileAccess.GetOpenError()}.");
        return JsonDocument.Parse(file.GetAsText());
    }

    internal static Vector3[] ReadPath(JsonElement definition, float maxGrade = float.PositiveInfinity)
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

    internal static Vector3 ReadVector(JsonElement tuple)
    {
        if (tuple.GetArrayLength() != 3) throw new FormatException("Survey points require x, y and z.");
        var point = new Vector3(tuple[0].GetSingle(), tuple[1].GetSingle(), tuple[2].GetSingle());
        if (!point.IsFinite()) throw new FormatException("Survey point must be finite.");
        return point;
    }
}
