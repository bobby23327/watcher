#if TOOLS
using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static class ObstacleBakeOutput
{
    internal const string LayoutPath = "res://world/voyage/obstacles/layout/north_reach_obstacles.tres";
    private const string ScriptDirectory = "res://world/voyage/obstacles/layout";

    internal static string Revision(Rect2 bounds, ObstacleBakeResult result)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("north-reach-obstacles-v1");
        writer.Write(result.Seed);
        BuoyBakeOutput.WritePoint(writer, bounds.Position);
        BuoyBakeOutput.WritePoint(writer, bounds.Size);
        foreach (var site in result.Sites)
        {
            var obstacle = site.Obstacle;
            writer.Write(obstacle.Id);
            writer.Write((int)obstacle.Kind);
            writer.Write(obstacle.Variant);
            BuoyBakeOutput.WritePoint(writer, obstacle.Center);
            writer.Write(obstacle.Yaw);
            writer.Write(obstacle.Seed);
            BuoyBakeOutput.WritePoint(writer, obstacle.HalfSize);
            writer.Write(site.Protection);
            writer.Write(site.Influence);
        }
        return "obstacles-" + Convert.ToHexString(SHA256.HashData(bytes.ToArray()).AsSpan(0, 12)).ToLowerInvariant();
    }

    internal static void WriteLayout(VoyageObstacle[] obstacles, string revision, bool check)
    {
        string path = ProjectSettings.GlobalizePath(LayoutPath);
        string content = LayoutText(obstacles, revision);
        if (check)
        {
            if (File.ReadAllText(path, Encoding.UTF8).ReplaceLineEndings("\n") != content)
                throw new InvalidDataException($"Stale obstacle layout at {LayoutPath}. Run the bake again.");
        }
        else File.WriteAllText(path, content);
    }

    private static string LayoutText(VoyageObstacle[] obstacles, string revision)
    {
        var text = new StringBuilder();
        text.AppendLine("[gd_resource type=\"Resource\" script_class=\"VoyageObstacleLayout\" format=3]");
        text.AppendLine();
        text.AppendLine($"[ext_resource type=\"Script\" path=\"{ScriptDirectory}/VoyageObstacleLayout.cs\" id=\"layout\"]");
        text.AppendLine($"[ext_resource type=\"Script\" path=\"{ScriptDirectory}/VoyageObstaclePlacement.cs\" id=\"placement\"]");
        foreach (var obstacle in obstacles) AppendPlacement(text, obstacle);
        text.AppendLine();
        text.AppendLine("[resource]");
        text.AppendLine("script = ExtResource(\"layout\")");
        text.AppendLine($"Revision = \"{revision}\"");
        var handles = obstacles.Select(obstacle => $"SubResource(\"{ResourceId(obstacle)}\")");
        text.AppendLine($"Placements = Array[ExtResource(\"placement\")]([{string.Join(", ", handles)}])");
        return text.ToString().ReplaceLineEndings("\n");
    }

    private static void AppendPlacement(StringBuilder text, VoyageObstacle obstacle)
    {
        text.AppendLine();
        text.AppendLine($"[sub_resource type=\"Resource\" id=\"{ResourceId(obstacle)}\"]");
        text.AppendLine("script = ExtResource(\"placement\")");
        text.AppendLine($"Id = \"{obstacle.Id}\"");
        text.AppendLine($"Kind = {(int)obstacle.Kind}");
        text.AppendLine($"Variant = {obstacle.Variant}");
        text.AppendLine($"Center = Vector2({F(obstacle.Center.X)}, {F(obstacle.Center.Y)})");
        text.AppendLine($"Yaw = {F(obstacle.Yaw)}");
        text.AppendLine($"Seed = {obstacle.Seed}");
    }

    private static string ResourceId(VoyageObstacle obstacle) => obstacle.Id.Replace('-', '_');
    internal static string F(float value) => value.ToString("G9", CultureInfo.InvariantCulture);
}
#endif
