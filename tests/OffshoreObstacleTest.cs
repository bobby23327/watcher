using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreObstacleTest : AsyncSceneTest
{
    private static readonly Vector2 WaveOnly = new(-100, -105);
    private static readonly Vector2 ImpactOnly = new(-68, -105);
    private static readonly Vector2 WaterlineOnly = new(-35, -105);
    private static readonly Vector2 Floating = new(-100, -75);
    private const float NearRadius = 4f;

    protected override async Task RunTest()
    {
        CheckWaterlineSources();
        var horizon = GD.Load<PackedScene>("res://world/weather/horizon.tscn").Instantiate<Horizon>();
        Root.AddChild(horizon);
        var model = horizon.GetNode<MeshInstance3D>("AbandonedBreakwaters");
        var piers = model.GetChildren().OfType<StaticBody3D>().ToArray();
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckPiers(piers);
        horizon.Position += new Vector3(1024, 0, -1024);
        horizon.ResetPhysicsInterpolation();
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckPiers(piers);
        horizon.Free();
        GD.Print("Offshore obstacles passed: independent waterlines and effects, fixed collision, open passages, and rebase.");
        Quit();
    }

    private void CheckWaterlineSources()
    {
        var station = new Node3D();
        var ocean = new Node3D();
        station.AddChild(ocean);
        var wave = AddFixedSource(station, WaveOnly, WaveBarrierGeometry.BarrierGroup, new BoxShape3D { Size = new(2, 4, 2) });
        var impact = AddFixedSource(station, ImpactOnly, WaveBarrierGeometry.ImpactGroup,
            new CylinderShape3D { Height = 4f, Radius = 0.45f });
        using var cube = new BoxMesh { Size = new(2, 4, 2) };
        AddFixedSource(station, WaterlineOnly, WaveBarrierGeometry.WaterlineGroup, cube.CreateConvexShape());
        AddFloatingGeometry(station);
        Root.AddChild(station);
        var bed = CoastTestSurvey.LoadFormer();
        var geometry = new WaveBarrierGeometry(station, ocean, bed);
        CheckEffects(geometry, bed);
        CheckChanges(geometry, wave, impact);
        geometry.Shutdown();
        station.Free();
    }

    private static StaticBody3D AddFixedSource(Node3D station, Vector2 point, string group, Shape3D shape)
    {
        var body = new StaticBody3D { Position = new(point.X, 0, point.Y) };
        body.AddToGroup(group);
        body.AddChild(new CollisionShape3D { Name = "Hull", Shape = shape });
        station.AddChild(body);
        return body;
    }

    private static void AddFloatingGeometry(Node3D station)
    {
        var branch = new Node3D();
        branch.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        branch.AddToGroup(WaveBarrierGeometry.ImpactGroup);
        PhysicsBody3D[] actors = [new RigidBody3D { Freeze = true }, new AnimatableBody3D(), new CharacterBody3D()];
        for (int index = 0; index < actors.Length; index++)
        {
            var actor = actors[index];
            actor.Position = new(Floating.X + index * 10, 0, Floating.Y);
            actor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * 2 } });
            actor.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = Vector3.One * 2 } });
            branch.AddChild(actor);
        }
        station.AddChild(branch);
    }

    private static void CheckEffects(WaveBarrierGeometry geometry, CoastalBathymetry bed)
    {
        var lines = geometry.CaptureWaterlineSampler()(0);
        Require(Near(lines.Waves, WaveOnly) && !Near(lines.Waves, ImpactOnly), "The impact-only collider obstructs waves.");
        Require(Near(lines.Impacts, ImpactOnly) && !Near(lines.Impacts, WaveOnly), "The wave-only collider emits shore effects.");
        Require(!Near(lines.Impacts, WaterlineOnly) && !Near(lines.Waves, WaterlineOnly), "The waterline-only collider enabled effects.");
        var all = geometry.WaterlineAt(0, WaveBarrierEffects.None);
        Require(Near(all, WaterlineOnly), "The convex hull did not produce a contact line.");
        for (int index = 0; index < 3; index++)
            Require(!Near(all, Floating + Vector2.Right * (index * 10)), "A moving body inherited coastal waterline effects.");
        var cells = CoastalImpactCells.Build(bed, 0, lines.Impacts);
        Require(cells.Any(c => c.Position.DistanceTo(ImpactOnly) < NearRadius && c.Kind == CoastalImpactKind.Pile),
            "An opted-in cylindrical hull did not produce a shore-impact cell.");
        Require(!cells.Any(c => c.Position.DistanceTo(WaveOnly) < NearRadius), "Wave-only geometry produced shore-impact cells.");
    }

    private static void CheckChanges(WaveBarrierGeometry geometry, StaticBody3D wave, StaticBody3D impact)
    {
        var before = geometry.CaptureWaterlineSampler();
        wave.Hide();
        Require(!geometry.Refresh(), "Hiding a static collider changed its physical waterline.");
        var waveShape = wave.GetNode<CollisionShape3D>("Hull");
        ((BoxShape3D)waveShape.Shape).Size *= 1.5f;
        Require(geometry.Refresh() && !before(0).Waves.SequenceEqual(geometry.WaterlineAt(0)),
            "Editing a registered collider did not update its waterline.");
        waveShape.Disabled = true;
        Require(geometry.Refresh() && geometry.CaptureWaterlineSampler()(0).Waves.Count == 0,
            "Disabling the shape left a wave barrier.");
        Require(Near(before(0).Waves, WaveOnly), "Changing a collider mutated a published waterline snapshot.");
        impact.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        Require(geometry.Refresh() && Near(geometry.CaptureWaterlineSampler()(0).Waves, ImpactOnly),
            "An impact source cannot opt into wave blocking.");
        impact.RemoveFromGroup(WaveBarrierGeometry.ImpactGroup);
        Require(geometry.Refresh() && geometry.CaptureWaterlineSampler()(0).Impacts.Count == 0,
            "Opting out of shore impacts left an emitter.");
    }

    private void CheckPiers(StaticBody3D[] piers)
    {
        Require(piers.Length == Horizon.OffshorePillars, "Every breakwater pier needs its own static body.");
        var space = Root.World3D.DirectSpaceState;
        for (int index = 0; index < piers.Length; index++)
        {
            var pier = piers[index];
            var waterline = pier.GlobalPosition with { Y = 0 };
            var ray = Ray(space, waterline, Vector3.Right);
            Require(ray.Count > 0 && ray["collider"].AsGodotObject() == pier, $"The hull missed pier {index + 1}.");
            if (index == 0) continue;
            var across = Xz(pier.GlobalPosition - piers[index - 1].GlobalPosition).Orthogonal().Normalized();
            var gap = waterline.Lerp(piers[index - 1].GlobalPosition with { Y = 0 }, 0.5f);
            CheckGap(space, gap, new Vector3(across.X, 0, across.Y));
        }
    }

    private static Godot.Collections.Dictionary Ray(PhysicsDirectSpaceState3D space, Vector3 center, Vector3 direction)
        => space.IntersectRay(PhysicsRayQueryParameters3D.Create(center - direction * 12f, center + direction * 12f));

    private static void CheckGap(PhysicsDirectSpaceState3D space, Vector3 gap, Vector3 across)
    {
        using var hull = new BoxShape3D { Size = new(3.2f, 1.2f, 7.6f) };
        using var query = new PhysicsShapeQueryParameters3D
        {
            Shape = hull,
            Transform = Transform3D.Identity.LookingAt(across).Translated(gap - across * 18f),
            Motion = across * 36f
        };
        Require(space.CastMotion(query)[0] == 1f, "A hull-sized sweep hit an invisible barrier in a pier gap.");
    }

    private static bool Near(IReadOnlyList<(Vector2 A, Vector2 B)> lines, Vector2 point) =>
        lines.Any(line => line.A.DistanceTo(point) < NearRadius);

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
