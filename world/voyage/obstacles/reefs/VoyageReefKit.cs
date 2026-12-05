using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

internal static class VoyageReefKit
{
    private const string ShaderPath = "res://world/voyage/obstacles/reefs/reef_stone.gdshader";
    private const int MeshCapacity = 24;
    private readonly record struct MeshKey(VoyageObstacleKind Kind, int Variant, int Seed, bool Proxy);
    private static readonly ConcurrentDictionary<(VoyageObstacleKind Kind, int Variant, int Seed), ReefLayout> Layouts = new();
    private static readonly Dictionary<(VoyageObstacleKind Kind, bool Proxy), ShaderMaterial> Finishes = new();
    private static readonly Dictionary<MeshKey, (Mesh Mesh, LinkedListNode<MeshKey> Age)> Meshes = [];
    private static readonly LinkedList<MeshKey> MeshAge = new();

    internal static Node3D CreateVisual(VoyageObstacle obstacle, bool proxy) => new MeshInstance3D
    {
        Name = proxy ? "ReefSilhouette" : "ReefRelief",
        Mesh = MeshFor(obstacle, proxy),
        MaterialOverride = Finish(obstacle.Kind, proxy),
        CastShadow = proxy ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
    };

    private static Mesh MeshFor(VoyageObstacle obstacle, bool proxy)
    {
        var key = new MeshKey(obstacle.Kind, obstacle.Variant, obstacle.Seed, proxy);
        if (Meshes.TryGetValue(key, out var cached))
        {
            MeshAge.Remove(cached.Age);
            MeshAge.AddLast(cached.Age);
            return cached.Mesh;
        }
        var surface = new DetailSurface();
        foreach (var solid in Layout(obstacle).Rock.Solids)
            if (!proxy || solid.Horizon) solid.DrawOn(surface);
        var mesh = surface.Build();
        Meshes.Add(key, (mesh, MeshAge.AddLast(key)));
        if (Meshes.Count > MeshCapacity)
        {
            Meshes.Remove(MeshAge.First.Value);
            MeshAge.RemoveFirst();
        }
        return mesh;
    }

    internal static Node3D CreateCollision(VoyageObstacle obstacle)
    {
        var body = new StaticBody3D { Name = "ReefCollision", CollisionLayer = 1, CollisionMask = 0 };
        foreach (var solid in Layout(obstacle).Rock.Solids)
            body.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = solid.Points } });
        return body;
    }

    internal static float BedElevation(VoyageObstacle obstacle, Vector2 localXZ)
    {
        if (!localXZ.IsFinite()) throw new ArgumentOutOfRangeException(nameof(localXZ));
        if (!new Rect2(-obstacle.HalfSize, obstacle.HalfSize * 2f).HasPoint(localXZ)) return float.NegativeInfinity;
        return Layout(obstacle).Bed.Sample(localXZ);
    }

    internal static IWaterlineSection Waterline(VoyageObstacle obstacle) => Layout(obstacle).Waterline(obstacle.HalfSize);

    internal static IReadOnlyList<Vector2> Passage(VoyageObstacle obstacle) => Layout(obstacle).Passage;
    internal static IReadOnlyList<Vector2> WarningAnchors(VoyageObstacle obstacle) => Layout(obstacle).WarningAnchors;
    internal static IReadOnlyList<Vector2> Outline(VoyageObstacle obstacle) => Layout(obstacle).Outline;

    internal static IReadOnlyList<Vector2> ShallowPassage(VoyageObstacle obstacle) =>
        Layout(obstacle).ShallowPassage ?? throw new ArgumentException("Only a breathing reef has an intertidal crossing.", nameof(obstacle));

    internal static Vector3 EffectAnchor(VoyageObstacle obstacle) =>
        Layout(obstacle).EffectAnchor ?? throw new ArgumentException("This reef lacks a local effect source.", nameof(obstacle));

    internal static Vector2 SurgeCenter(VoyageObstacle obstacle) => obstacle.Kind == VoyageObstacleKind.Blowhole
        ? ReefBlowhole.SurgeCenter(EffectAnchor(obstacle))
        : throw new ArgumentException("Only a blowhole has a surge center.", nameof(obstacle));

    private static ReefLayout Layout(VoyageObstacle obstacle) =>
        Layouts.GetOrAdd((obstacle.Kind, obstacle.Variant, obstacle.Seed), static key => Build(key.Kind, key.Variant, key.Seed));

    private static ReefLayout Build(VoyageObstacleKind kind, int variant, int seed)
    {
        if (variant is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(variant));
        var rock = new ReefRelief(unchecked(seed + (int)kind * 109 + variant * 619));
        return kind switch
        {
            VoyageObstacleKind.BasaltArch => ReefArch.Build(rock, variant),
            VoyageObstacleKind.BreathingReef => ReefShallows.Build(rock, variant),
            VoyageObstacleKind.Magnetite => ReefMagnetite.Build(rock, variant),
            VoyageObstacleKind.Blowhole => ReefBlowhole.Build(rock, variant),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No reef layout is registered."),
        };
    }

    private static ShaderMaterial Finish(VoyageObstacleKind kind, bool proxy)
    {
        if (Finishes.TryGetValue((kind, proxy), out var found)) return found;
        var shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException($"Could not load {ShaderPath}.");
        var finish = new ShaderMaterial { Shader = shader };
        finish.SetShaderParameter("rock_type", (int)(kind - VoyageObstacleKind.BasaltArch));
        finish.SetShaderParameter("simplified", proxy);
        Finishes.Add((kind, proxy), finish);
        return finish;
    }
}

internal sealed class ReefLayout
{
    private VoyageReefWaterline _waterline;
    internal ReefRelief Rock { get; }
    internal ReefBed Bed { get; }
    internal IReadOnlyList<Vector2> Passage { get; }
    internal IReadOnlyList<Vector2> WarningAnchors { get; }
    internal IReadOnlyList<Vector2> Outline { get; }
    internal IReadOnlyList<Vector2> ShallowPassage { get; }
    internal Vector3? EffectAnchor { get; }

    internal IWaterlineSection Waterline(Vector2 halfSize) => _waterline ??= new(halfSize, Bed);

    internal ReefLayout(ReefRelief rock, Vector2[] passage, Vector2[] warningAnchors,
        Vector2[] shallowPassage = null, Vector3? effectAnchor = null)
    {
        Rock = rock;
        Bed = new(rock.Solids);
        Passage = Array.AsReadOnly(passage);
        WarningAnchors = Array.AsReadOnly(warningAnchors);
        ShallowPassage = shallowPassage == null ? null : Array.AsReadOnly(shallowPassage);
        EffectAnchor = effectAnchor;
        Vector2[] hull = Geometry2D.ConvexHull(rock.Solids.SelectMany(solid => solid.Points.Select(ReefRelief.Xz)).ToArray());
        Outline = Array.AsReadOnly(hull[..^1]);
    }
}
