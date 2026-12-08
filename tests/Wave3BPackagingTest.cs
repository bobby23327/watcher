using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FileAccess = Godot.FileAccess;

public partial class Wave3BPackagingTest : AsyncSceneTest
{
    private const string Directory = "res://world/island/window_station/";
    private const string IslandPath = Directory + "window_island.tscn";
    private const string CollisionPath = Directory + "rock_collision.scn";
    private const string MissingBakePath = Directory + "missing_rock_collision.scn";
    private const string PrototypePath = "res://prototypes/";
    private const int RockCount = 41;
    private const int TriangleCount = 292794;

    protected override async Task RunTest()
    {
        Require(!ResourceLoader.HasCached(CollisionPath), "The first WATCH instantiation must start with a cold collision bake.");
        var scene = LoadScene(IslandPath);
        var first = Attach(scene, Transform3D.Identity);
        Require(first.RockCollisionFile == CollisionPath, "The production WATCH scene must select the collision bake.");
        VerifyDependencies(first);
        var baked = LoadScene(CollisionPath).Instantiate<Node3D>();
        Require(baked.GetChildCount() == RockCount, "The bake must contain all WATCH rocks.");
        var offset = new Transform3D(new Basis(Vector3.Up, 0.4f), new Vector3(450f, 5f, 30f));
        var second = Attach(scene, offset);
        int triangles = VerifyCollisions(first, baked, compareFaces: true);
        VerifyCollisions(second, baked, compareFaces: false);
        Require(triangles == TriangleCount, $"Expected {TriangleCount} triangles, found {triangles}.");
        await ToSignal(this, SignalName.PhysicsFrame);
        first.Free();
        second.Free();

        Require(!ResourceLoader.Exists(MissingBakePath), "The fallback test requires an absent resource.");
        var fallback = Attach(scene, Transform3D.Identity, MissingBakePath);
        Require(VerifyCollisions(fallback, baked, compareFaces: true, usesBake: false) == TriangleCount,
            "An absent bake must rebuild the same WATCH collisions.");
        fallback.Free();
        baked.Free();
        GD.Print($"Wave3B packaging PASS: {RockCount} shared baked colliders, {triangles} exact triangles, "
            + "0 runtime trimesh replacements on the baked path, fallback parity, 0 prototype dependencies.");
        Quit();
    }

    private WindowStationIsland Attach(PackedScene scene, Transform3D transform, string collisionPath = null)
    {
        var island = scene.Instantiate<WindowStationIsland>();
        island.Transform = transform;
        if (collisionPath != null) island.RockCollisionFile = collisionPath;
        Root.AddChild(island);
        return island;
    }

    private static int VerifyCollisions(WindowStationIsland island, Node3D baked, bool compareFaces, bool usesBake = true)
    {
        var geology = island.GetNode<Node3D>("Geology");
        Require(geology.GetChildCount() == RockCount, "The WATCH scene must contain every surveyed rock.");
        int vertices = 0;
        foreach (MeshInstance3D rock in geology.GetChildren())
        {
            var sourceBody = baked.GetNode<StaticBody3D>(rock.Name.ToString());
            var source = sourceBody.GetChild<CollisionShape3D>(0);
            var body = rock.GetChild<StaticBody3D>(0);
            var collider = body.GetChild<CollisionShape3D>(0);
            var shape = (ConcavePolygonShape3D)collider.Shape;
            Require(body.GetChildCount() == 1 && shape.BackfaceCollision && !collider.Disabled,
                $"{rock.Name} must have one active, two-sided concave shape.");
            Require((shape == source.Shape) == usesBake, $"{rock.Name} has the wrong collision shape identity.");
            var expected = geology.GlobalTransform * sourceBody.Transform * source.Transform;
            Require(rock.Transform.IsEqualApprox(sourceBody.Transform) && collider.GlobalTransform.IsEqualApprox(expected),
                $"{rock.Name} has moved away from its surveyed collision transform.");
            Require(body.IsInGroup("island_walkable") && body.GetMeta("ground_surface").AsGodotObject() == island.Ground,
                $"{rock.Name} lost its walking surface.");
            if (compareFaces) vertices += CompareFaces(rock, shape);
        }
        return vertices / 3;
    }

    private static int CompareFaces(MeshInstance3D rock, ConcavePolygonShape3D shape)
    {
        var faces = shape.GetFaces();
        Require(faces.AsSpan().SequenceEqual(rock.Mesh.GetFaces()), $"{rock.Name} collision triangles differ from the mesh.");
        return faces.Length;
    }

    private static void VerifyDependencies(WindowStationIsland island)
    {
        string layoutPath = island.TerrainLayout.SourceFile;
        using var layout = TerrainLayout.OpenDocument(layoutPath);
        var pending = new Queue<string>([IslandPath, CollisionPath, layoutPath,
            layout.RootElement.GetProperty("erosion_mesh").GetString()]);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryDequeue(out string path))
        {
            Require(!path.StartsWith(PrototypePath, StringComparison.Ordinal), $"WATCH depends on {path}.");
            if (!visited.Add(path)) continue;
            if (Path.GetExtension(path) is ".cs" or ".gd" or ".gdshader" or ".gdshaderinc" or ".tscn" or ".tres" or ".json")
                Require(!FileAccess.GetFileAsString(path).Contains(PrototypePath, StringComparison.Ordinal),
                    $"{path} references a prototype resource.");
            foreach (string dependency in ResourceLoader.GetDependencies(path))
                pending.Enqueue(ResolveDependency(dependency));
        }
    }

    private static string ResolveDependency(string dependency)
    {
        var parts = dependency.Split("::");
        if (!parts[0].StartsWith("uid://", StringComparison.Ordinal)) return parts[0];
        long id = ResourceUid.TextToId(parts[0]);
        if (ResourceUid.HasId(id)) return ResourceUid.GetIdPath(id);
        if (parts.Length == 3) return parts[2];
        throw new InvalidOperationException($"Cannot resolve WATCH dependency {dependency}.");
    }

    private static PackedScene LoadScene(string path) => GD.Load<PackedScene>(path)
        ?? throw new InvalidOperationException($"Cannot load {path}.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
