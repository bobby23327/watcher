using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class ReefGeometryTest : AsyncSceneTest
{
    private const float HighTide = 0.9f;
    private const float LowTide = -HighTide;
    private const float DraftWithClearance = 0.6f;
    private const float ContactTolerance = 0.08f;
    private const float TriangleEdgeTolerance = 0.0000005f;
    private readonly record struct HullPart(Shape3D Shape, Transform3D Pose);
    private readonly record struct BedScan(int Samples, float LargestError);
    private PhysicsDirectSpaceState3D Space => Root.World3D.DirectSpaceState;

    protected override async Task RunTest()
    {
        const string LaunchPath = "res://game/voyage/boat/survey_boat.tscn";
        var launch = GD.Load<PackedScene>(LaunchPath).Instantiate<Node3D>();
        var hull = launch.GetChildren().OfType<CollisionShape3D>().Where(shape => !shape.Disabled)
            .Select(shape => new HullPart(shape.Shape, shape.Transform)).ToArray();
        launch.Free();
        Require(hull.Length >= 20, "The passage probe needs the survey launch's full hull and wheelhouse.");
        VoyageObstacleKind[] kinds = [VoyageObstacleKind.BasaltArch, VoyageObstacleKind.BreathingReef,
            VoyageObstacleKind.Magnetite, VoyageObstacleKind.Blowhole];
        foreach (var kind in kinds)
        for (int variant = 0; variant < 3; variant++)
            await Verify(new($"{kind}-{variant}", kind, variant, new(61f, -47f), 0.52f, 413 + 139 * variant), hull);
        Quit();
    }

    private async Task Verify(VoyageObstacle reef, HullPart[] hull)
    {
        var near = (MeshInstance3D)VoyageReefKit.CreateVisual(reef, false);
        var far = (MeshInstance3D)VoyageReefKit.CreateVisual(reef, true);
        var vertices = Vertices(near);
        int farVertices = Vertices(far).Length;
        Require(farVertices > 0 && farVertices < vertices.Length * 0.7f, $"{reef.Id} needs a separate horizon mesh.");
        var body = (StaticBody3D)VoyageReefKit.CreateCollision(reef);
        int shapes = body.GetChildCount();
        Require(shapes is > 0 and <= 64 && body.GetChildren().OfType<CollisionShape3D>().All(node => node.Shape is ConvexPolygonShape3D),
            $"{reef.Id} needs a bounded compound collision.");
        near.Free();
        far.Free();
        Root.AddChild(body);
        body.Transform = new(new Basis(Vector3.Up, reef.Yaw), ReefRelief.Point(reef.Center, 0f));
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        var scan = CheckBed(reef, body.Transform, vertices);
        CheckPassage(reef, body.Transform, hull);
        if (reef.Kind == VoyageObstacleKind.Blowhole) CheckOpening(reef, body.Transform, hull);
        GD.Print($"{reef.Id}: {vertices.Length / 3} near / {farVertices / 3} far faces, {shapes} convex shapes, "
            + $"{scan.Samples} soundings, {scan.LargestError:F3} m largest collision error.");
        body.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private BedScan CheckBed(VoyageObstacle reef, Transform3D pose, Vector3[] vertices)
    {
        var half = reef.HalfSize;
        Require(vertices.All(p => Mathf.Abs(p.X) <= half.X && Mathf.Abs(p.Z) <= half.Y), $"{reef.Id} escaped its chart footprint.");
        Require(float.IsNegativeInfinity(VoyageReefKit.BedElevation(reef, half + Vector2.One)), $"{reef.Id} covers open sea.");
        int count = 0;
        float maximumError = 0f;
        for (float z = -half.Y + 1.13f; z < half.Y; z += 2.73f)
        for (float x = -half.X + 1.31f; x < half.X; x += 2.67f)
        {
            Vector2 point = new(x, z);
            float bed = VoyageReefKit.BedElevation(reef, point);
            if (!float.IsFinite(bed)) continue;
            const float ProbeClearance = 0.02f;
            float visible = VisibleBed(vertices, point, bed + ProbeClearance);
            float contact = RayHeight(pose, point, bed + ProbeClearance);
            float error = Mathf.Abs(contact - bed);
            Require(Mathf.Abs(visible - bed) < 0.005f && error < ContactTolerance,
                $"{reef.Id} sounding at {point} reports {bed:F3} m against {visible:F3} m visual and {contact:F3} m collision.");
            maximumError = Mathf.Max(maximumError, error);
            count++;
        }
        Require(count > 70, $"{reef.Id} did not provide a substantial reef bed.");
        return new(count, maximumError);
    }

    private void CheckPassage(VoyageObstacle reef, Transform3D pose, HullPart[] hull)
    {
        var through = VoyageReefKit.Passage(reef);
        Require(LaunchFits(through, pose, hull, LowTide, 1.5f) && LaunchFits(through, pose, hull, HighTide, 1.5f),
            $"{reef.Id} cannot pass the survey launch at both tide extremes.");
        if (reef.Kind == VoyageObstacleKind.BasaltArch)
        {
            float bed = VoyageReefKit.BedElevation(reef, Vector2.Zero);
            float roof = RayHeight(pose, Vector2.Zero, 30f);
            Require(bed < -4f && roof > 13f, $"{reef.Id} needs a span over the lower passage.");
        }
        if (reef.Kind != VoyageObstacleKind.BreathingReef) return;
        var across = VoyageReefKit.ShallowPassage(reef);
        float crest = VoyageReefKit.BedElevation(reef, across[1].Lerp(across[2], 0.5f));
        Require(HighTide - crest > DraftWithClearance && LowTide - crest < 0f, $"{reef.Id} has no tide-dependent clearance.");
        const float TimeStep = 0.25f;
        Require(LaunchFits(across, pose, hull, HighTide, 3f * TimeStep)
            && LaunchFits(across, pose, hull, HighTide, 4.5f * TimeStep)
            && !LaunchFits(across, pose, hull, LowTide, 4.5f * TimeStep), $"{reef.Id} shallow crossing lacks a physical tide window.");
    }

    private bool LaunchFits(IReadOnlyList<Vector2> route, Transform3D pose, HullPart[] hull, float tide, float step)
    {
        using var query = new PhysicsShapeQueryParameters3D { CollisionMask = 1 };
        for (int i = 1; i < route.Count; i++)
        {
            Vector2 run = route[i] - route[i - 1];
            Basis orientation = new(Vector3.Up, Mathf.Atan2(-run.X, -run.Y));
            int segments = Mathf.CeilToInt(run.Length() / step);
            for (int segment = 0; segment <= segments; segment++)
            {
                Vector2 point = route[i - 1] + run * (segment / (float)segments);
                var boatPose = pose * new Transform3D(orientation, ReefRelief.Point(point, tide));
                foreach (var part in hull)
                {
                    query.Shape = part.Shape;
                    query.Transform = boatPose * part.Pose;
                    if (Space.IntersectShape(query, 1).Count != 0) return false;
                }
            }
        }
        return true;
    }

    private void CheckOpening(VoyageObstacle reef, Transform3D pose, HullPart[] hull)
    {
        var source = ReefRelief.Xz(VoyageReefKit.EffectAnchor(reef));
        float shaft = RayHeight(pose, source, 9f);
        float canopy = RayHeight(pose, source + new Vector2(0f, -6f), 9f);
        using var oceanEntry = PhysicsRayQueryParameters3D.Create(
            pose * ReefRelief.Point(source + new Vector2(0f, -19f), -1f), pose * ReefRelief.Point(source, -1f), 1);
        Require(shaft < -4f && canopy > 1f && Space.IntersectRay(oceanEntry).Count == 0,
            $"{reef.Id} lost the vent shaft or its sea-facing cavity.");
        Vector2 surge = VoyageReefKit.SurgeCenter(reef);
        Vector2[] approach = [surge + Vector2.Up * 9f, surge];
        Require(LaunchFits(approach, pose, hull, LowTide, 0.8f) && LaunchFits(approach, pose, hull, 0f, 0.8f)
            && LaunchFits(approach, pose, hull, HighTide, 0.8f), $"{reef.Id} surge center is shielded by rock.");
    }

    private float RayHeight(Transform3D pose, Vector2 point, float start)
    {
        using var query = PhysicsRayQueryParameters3D.Create(
            pose * ReefRelief.Point(point, start), pose * ReefRelief.Point(point, -11f), 1);
        using var hit = Space.IntersectRay(query);
        return hit.Count == 0 ? float.NegativeInfinity : hit["position"].AsVector3().Y;
    }

    private static float VisibleBed(Vector3[] vertices, Vector2 point, float maximum)
    {
        float result = float.NegativeInfinity;
        for (int i = 0; i < vertices.Length; i += 3)
        {
            var a = vertices[i];
            var b = vertices[i + 1];
            var c = vertices[i + 2];
            Vector2 first = ReefRelief.Xz(b - a), second = ReefRelief.Xz(c - a);
            float area = first.Cross(second);
            if (area <= 0.0001f) continue;
            Vector2 fromA = point - ReefRelief.Xz(a);
            float u = fromA.Cross(second) / area, v = first.Cross(fromA) / area;
            if (u < -TriangleEdgeTolerance || v < -TriangleEdgeTolerance || u + v > 1f + TriangleEdgeTolerance) continue;
            float height = a.Y + (b.Y - a.Y) * u + (c.Y - a.Y) * v;
            if (height <= maximum) result = Mathf.Max(result, height);
        }
        return result;
    }

    private static Vector3[] Vertices(MeshInstance3D node)
    {
        Require(node.Mesh.GetSurfaceCount() == 1, "Reef relief must fit in one draw batch per detail level.");
        using var surface = node.Mesh.SurfaceGetArrays(0);
        return surface[(int)Mesh.ArrayType.Vertex].AsVector3Array();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
