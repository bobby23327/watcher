using Godot;
using System;
using System.Collections.Generic;

internal static class VoyageStructureKit
{
    internal const string Directory = "res://world/voyage/obstacles/structures";
    private static readonly Dictionary<(VoyageObstacleKind Kind, int Variant), StructureCollisionPiece[]> Collisions = [];

    internal static string VisualScenePath(VoyageObstacle obstacle, bool proxy)
    {
        string type = obstacle.Kind switch
        {
            VoyageObstacleKind.Platform => "platform",
            VoyageObstacleKind.Fortress => "fortress",
            VoyageObstacleKind.Bridge => "bridge",
            VoyageObstacleKind.Dam => "dam",
            VoyageObstacleKind.Wreck => "wreck",
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure."),
        };
        string variant = Alternate(obstacle.Variant) ? "2" : "1";
        string detail = proxy ? "proxy" : "near";
        return $"{Directory}/models/{type}_{variant}_{detail}.scn";
    }

    internal static Node3D CreateVisual(VoyageObstacle obstacle, bool proxy)
    {
        string path = VisualScenePath(obstacle, proxy);
        var scene = ResourceLoader.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Missing megastructure scene {path}.");
        return scene.Instantiate<Node3D>();
    }

    internal static Node3D CreateCollision(VoyageObstacle obstacle)
    {
        // The structure builders use only kind and variant; the chart seed drives exterior effects.
        var key = (obstacle.Kind, obstacle.Variant);
        if (!Collisions.TryGetValue(key, out var pieces))
        {
            pieces = Assemble(obstacle, StructureBuild.Collision).CollisionPieces();
            Collisions.Add(key, pieces);
        }
        var body = new StaticBody3D { Name = "Collision", CollisionLayer = 1, CollisionMask = 0 };
        foreach (var (shape, transform) in pieces)
            body.AddChild(new CollisionShape3D { Shape = shape, Transform = transform });
        return body;
    }

    internal static ReadOnlySpan<Vector2> FortressColumnCenters(int variant)
        => StructureFortress.Centres(Alternate(variant));

    internal static float FortressColumnRadius(int variant)
        => StructureFortress.Radius(Alternate(variant));

    internal static bool RoofBlocksRain(VoyageObstacle obstacle, Vector2 chart, float height, Vector3 rainward)
    {
        Vector2 point = obstacle.ToLocal(chart);
        Vector2 slope = new Vector2(rainward.X, rainward.Z).Rotated(obstacle.Yaw) / rainward.Y;
        var origin = new Vector3(point.X, height, point.Y);
        var ray = new Vector3(slope.X, 1f, slope.Y);
        bool alternate = Alternate(obstacle.Variant);
        return obstacle.Kind switch
        {
            VoyageObstacleKind.Fortress => StructureFortress.BlocksRain(alternate, origin, ray),
            VoyageObstacleKind.Bridge => StructureBridge.BlocksRain(alternate, origin, ray),
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a fortress or bridge.")
        };
    }

    internal static bool TryGetRoofHeight(VoyageObstacle obstacle, Vector2 localPoint, out float height)
    {
        bool alternate = Alternate(obstacle.Variant);
        height = 0f;
        return obstacle.Kind switch
        {
            VoyageObstacleKind.Platform => StructurePlatform.TryRoof(alternate, localPoint, out height),
            VoyageObstacleKind.Fortress => StructureFortress.TryRoof(alternate, localPoint, out height),
            VoyageObstacleKind.Bridge => StructureBridge.TryRoof(alternate, localPoint, out height),
            VoyageObstacleKind.Dam => StructureDam.TryRoof(alternate, localPoint, out height),
            VoyageObstacleKind.Wreck => false,
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure."),
        };
    }

    internal static StructureAssembly Assemble(VoyageObstacle obstacle, StructureBuild mode)
    {
        bool alternate = Alternate(obstacle.Variant);
        var build = new StructureAssembly(mode);
        switch (obstacle.Kind)
        {
            case VoyageObstacleKind.Platform: StructurePlatform.Build(build, alternate); break;
            case VoyageObstacleKind.Fortress: StructureFortress.Build(build, alternate); break;
            case VoyageObstacleKind.Bridge: StructureBridge.Build(build, alternate); break;
            case VoyageObstacleKind.Dam: StructureDam.Build(build, alternate); break;
            case VoyageObstacleKind.Wreck: StructureWreck.Build(build, alternate); break;
            default: throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure.");
        }
        return build;
    }

    private static bool Alternate(int variant) => variant switch
    {
        0 => false,
        1 => true,
        _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Expected variant 0 or 1."),
    };
}
