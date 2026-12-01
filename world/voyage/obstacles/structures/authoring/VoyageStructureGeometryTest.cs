using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageStructureGeometryTest : AsyncSceneTest
{
    private const uint StructureLayer = 1;
    private const float Tolerance = 0.05f;
    private static readonly BoxShape3D SurveyLaunchEnvelope = new() { Size = new(2.67f, 6.6f, 7.60f) };
    private static readonly BoxShape3D PlatformLane = new() { Size = new(24f, 27f, 7.60f) };
    private static readonly BoxShape3D DamLane = new() { Size = new(24f, 10f, 7.60f) };
    private PhysicsDirectSpaceState3D Space => Root.World3D.DirectSpaceState;

    protected override async Task RunTest()
    {
        foreach (VoyageObstacleKind kind in Enum.GetValues<VoyageObstacleKind>())
        {
            var first = new VoyageObstacle("geometry-test", kind, 0, Vector2.Zero, 0f, 0);
            if (!first.IsMegastructure) continue;
            for (int variant = 0; variant <= 1; variant++)
                await Check(first with { Variant = variant });
        }
        GD.Print("Megastructure geometry passed for all five families and both variants.");
        Quit();
    }

    private async Task Check(VoyageObstacle obstacle)
    {
        string label = $"{obstacle.Kind} [{obstacle.Variant}]";
        Node3D near = AssembleNear(obstacle);
        Node3D proxy = VoyageStructureKit.CreateVisual(obstacle, true);
        Root.AddChild(near);
        Root.AddChild(proxy);
        CheckMeshPair(obstacle, near, proxy, label);
        CheckVisualOpenings(obstacle, near, label);
        CheckVisualOpenings(obstacle, proxy, label);
        var solid = (StaticBody3D)VoyageStructureKit.CreateCollision(obstacle);
        Require(solid.GetChildCount() is > 0 and <= 60, $"{label} collision shape count={solid.GetChildCount()}.");
        foreach (Node child in solid.GetChildren())
            Require(child is CollisionShape3D { Shape: BoxShape3D or CylinderShape3D or ConvexPolygonShape3D },
                $"{label} has a non-convex collision shape.");
        Root.AddChild(solid);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckCollision(obstacle, label);
        solid.Free();
        await ToSignal(this, SignalName.PhysicsFrame);
        near.Free();
        proxy.Free();
    }

    private static Node3D AssembleNear(VoyageObstacle obstacle)
    {
        string path = VoyageStructureKit.VisualScenePath(obstacle, false);
        var baked = ResourceLoader.Load<PackedScene>(path) ?? throw new InvalidOperationException($"Missing {path}.");
        var assembly = new VoyageStructureVisualAssembly(baked);
        var state = baked.GetState();
        for (int index = 1; index < state.GetNodeCount(); index++)
        {
            bool finished = assembly.AttachNext();
            Require(assembly.Root.GetChildCount() == index && finished == (index == state.GetNodeCount() - 1),
                $"Visual assembly for {path} must install one sector per step.");
            var sector = assembly.Root.GetChild<MeshInstance3D>(index - 1);
            Require(sector.Name == state.GetNodeName(index) && sector.Mesh == state.GetNodePropertyValue(index, 0).AsGodotObject(),
                $"Visual assembly changed the authored sector {path}/{sector.Name}.");
        }
        return assembly.Root;
    }

    private static void CheckMeshPair(VoyageObstacle obstacle, Node3D near, Node3D proxy, string label)
    {
        (Aabb close, int closeCount) = Inspect(near, false, label);
        (Aabb distant, int distantCount) = Inspect(proxy, true, label);
        Require(distantCount is >= 400 and <= 1200, $"{label} proxy has {distantCount} triangles.");
        Require(closeCount >= distantCount * 3 && closeCount <= 55_000, $"{label} near has {closeCount} triangles.");
        CheckBounds(obstacle, close, label);
        CheckBounds(obstacle, distant, label);
        Vector3 delta = (close.Size - distant.Size).Abs();
        Require(delta.X < 7.2f && delta.Y < 4.5f && delta.Z < 4.5f, $"{label} proxy envelope diff={delta}.");
        if (obstacle.Kind == VoyageObstacleKind.Platform)
            Require(close.Size.Y is >= 60f and <= 90f, $"{label} total height {close.Size.Y} m.");
        if (obstacle.Kind == VoyageObstacleKind.Wreck)
        {
            Require(close.Size.X is >= 180f and <= 220f, $"{label} visible length {close.Size.X} m.");
            Aabb screw = near.GetNode<MeshInstance3D>("ExposedScrew").GetAabb();
            Require(screw.Position.Y < 0f && screw.End.Y > 2f, $"{label} propeller must break the waterline.");
        }
        GD.Print($"{label}  near={closeCount} tris/{near.GetChildCount()} sectors  proxy={distantCount} tris  envelope={close}");
    }

    private static (Aabb, int) Inspect(Node3D root, bool proxy, string label)
    {
        Require(root.GetChildCount() > 0 && root.Transform == Transform3D.Identity, $"{label} needs a local origin.");
        if (proxy) Require(root.GetChildCount() == 1, $"{label} proxy needs a single draw sector.");
        Aabb bounds = root.GetChild<MeshInstance3D>(0).GetAabb();
        int triangles = 0;
        var material = root.GetChild<MeshInstance3D>(0).Mesh.SurfaceGetMaterial(0);
        foreach (Node child in root.GetChildren())
        {
            var instance = (MeshInstance3D)child;
            Require(instance.Layers == 1 && instance.Transform == Transform3D.Identity, $"{label} has a misplaced sector.");
            if (proxy)
                Require(instance.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off, $"{label} has proxy shadows.");
            Require(instance.Mesh.GetSurfaceCount() == 1 && instance.Mesh.SurfaceGetMaterial(0) == material,
                $"{label} must share a single material.");
            bounds = bounds.Merge(instance.GetAabb());
            triangles += CheckTriangles(instance.Mesh, label + "/" + child.Name);
        }
        return (bounds, triangles);
    }

    private static int CheckTriangles(Mesh mesh, string label)
    {
        var data = mesh.SurfaceGetArrays(0);
        Vector3[] vertices = data[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        Vector3[] normals = data[(int)Mesh.ArrayType.Normal].AsVector3Array();
        int[] indices = data[(int)Mesh.ArrayType.Index].AsInt32Array();
        for (int i = 0; i < indices.Length; i += 3)
        {
            Vector3 a = vertices[indices[i]];
            Vector3 b = vertices[indices[i + 1]];
            Vector3 c = vertices[indices[i + 2]];
            Vector3 normal = (c - a).Cross(b - a);
            Require(normal.IsFinite() && normal.LengthSquared() > 1e-12f, $"{label} degenerate triangle {i / 3}.");
            Require(normal.Dot(normals[indices[i]]) > 0f, $"{label} inward triangle {i / 3}.");
        }
        return indices.Length / 3;
    }

    private static void CheckBounds(VoyageObstacle obstacle, Aabb bounds, string label)
    {
        Vector2 half = obstacle.HalfSize;
        Vector3 min = bounds.Position;
        Vector3 max = bounds.End;
        Require(min.X >= -half.X - Tolerance && max.X <= half.X + Tolerance &&
                min.Z >= -half.Y - Tolerance && max.Z <= half.Y + Tolerance,
            $"{label} exceeds chart half-size {half}: {bounds}.");
        Require(min.Y <= -12f && max.Y > 20f, $"{label} should extend below water: {bounds}.");
    }

    private static void CheckVisualOpenings(VoyageObstacle obstacle, Node3D visual, string label)
    {
        if (obstacle.Kind == VoyageObstacleKind.Wreck) return;
        float[] xPositions = obstacle.Kind switch
        {
            VoyageObstacleKind.Platform or VoyageObstacleKind.Dam => [-11.98f, 0f, 11.98f],
            VoyageObstacleKind.Bridge => [-46f, 46f],
            _ => [0f],
        };
        float[] elevations = obstacle.Kind == VoyageObstacleKind.Platform ? [-2f, 0.19f, 15f, 24f] : [-2f, 0.19f, 6f];
        foreach (float x in xPositions)
        {
            foreach (float y in elevations)
            {
                Vector3 a = new(x, y, -obstacle.HalfSize.Y - 0.7f);
                Vector3 b = a with { Z = obstacle.HalfSize.Y + 0.7f };
                Require(!IntersectsVisual(visual, a, b), $"{label}/{visual.Name} blocks the opening at x={x}, y={y}.");
            }
        }
    }

    private static bool IntersectsVisual(Node3D root, Vector3 a, Vector3 b)
    {
        foreach (Node child in root.GetChildren())
        {
            Vector3[] faces = ((MeshInstance3D)child).Mesh.GetFaces();
            for (int i = 0; i < faces.Length; i += 3)
                if (Geometry3D.SegmentIntersectsTriangle(a, b, faces[i], faces[i + 1], faces[i + 2]).VariantType
                    == Variant.Type.Vector3) return true;
        }
        return false;
    }

    private void CheckCollision(VoyageObstacle obstacle, string label)
    {
        float far = obstacle.HalfSize.Y + 10f;
        switch (obstacle.Kind)
        {
            case VoyageObstacleKind.Platform:
                Sweep(0f, 8f, far, PlatformLane, label);
                Hit(new(32f, 0, -43f), new(32f, 0, -24f), label);
                break;
            case VoyageObstacleKind.Fortress:
                Sweep(0f, 3f, far, SurveyLaunchEnvelope, label);
                CheckFortressColumns(obstacle.Variant, label);
                break;
            case VoyageObstacleKind.Bridge:
                Sweep(-46f, 3f, far, SurveyLaunchEnvelope, label);
                Sweep(46f, 3f, far, SurveyLaunchEnvelope, label);
                Hit(new(0f, 0, -far), new(0f, 0, -11.6f), label);
                break;
            case VoyageObstacleKind.Dam:
                Sweep(0f, 2.1f, far, DamLane, label);
                Sweep(obstacle.HalfSize.X + 4, 3f, far, SurveyLaunchEnvelope, label);
                Sweep(-obstacle.HalfSize.X - 4, 3f, far, SurveyLaunchEnvelope, label);
                Hit(new(50f, 0, -far), new(50f, 0, far), label);
                break;
            case VoyageObstacleKind.Wreck:
                Hit(new(0f, -3.0f, -far), new(0f, -3.0f, far), label);
                break;
        }
    }

    private void CheckFortressColumns(int variant, string label)
    {
        float radius = VoyageStructureKit.FortressColumnRadius(variant);
        foreach (Vector2 c in VoyageStructureKit.FortressColumnCenters(variant))
        {
            float outward = c.Y < 0 ? -1f : 1f;
            Vector3 target = new(c.X, 0, c.Y);
            Vector3 hit = Hit(target + Vector3.Back * (radius + 9f) * outward, target, label);
            Require(Mathf.Abs(hit.DistanceTo(target) - radius) < Tolerance, $"{label} waterline radius differs at {c}.");
        }
    }

    private void Sweep(float x, float y, float far, Shape3D shape, string label)
    {
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = shape, CollisionMask = StructureLayer, Transform = new(Basis.Identity, new(x, y, -far)),
            Motion = new Vector3(0, 0, far * 2f),
        };
        Require(Space.IntersectShape(query).Count == 0, $"{label} blocked at start x={x}.");
        float[] fractions = Space.CastMotion(query);
        Require(fractions[0] >= 0.999f, $"{label} opening blocked at x={x}, fraction={fractions[0]}.");
    }

    private Vector3 Hit(Vector3 from, Vector3 to, string label)
    {
        var hit = Space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to, StructureLayer));
        Require(hit.Count > 0, $"{label} lacks waterline collision between {from} and {to}.");
        return hit["position"].AsVector3();
    }

    private static void Require(bool condition, string problem)
    {
        if (!condition) throw new InvalidOperationException(problem);
    }
}
