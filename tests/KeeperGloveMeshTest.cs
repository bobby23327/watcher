using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperGloveMeshTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        Root.AddChild(player);
        var rig = player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var left = CheckGlove(rig.GetNode<MeshInstance3D>("LeftGlove"));
        var right = CheckGlove(rig.GetNode<MeshInstance3D>("RightGlove"));
        Require(left.SetEquals(right), "The gloves must share the same mirrored grain coordinates.");
        CheckHandShapes(rig);
        player.Free();
        GD.Print("Keeper gloves have continuous closed surfaces and matching anatomical poses.");
        Quit();
        return Task.CompletedTask;
    }

    private static HashSet<Vector3> CheckGlove(MeshInstance3D glove)
    {
        Require(glove.Skin != null && glove.Mesh.GetSurfaceCount() == 1, $"{glove.Name} must have one skinned surface.");
        Require(glove.Mesh.SurfaceGetMaterial(0) is ShaderMaterial material &&
            material.GetShaderParameter("spatial_leather").AsBool(), $"{glove.Name} has no leather finish.");
        var arrays = glove.Mesh.SurfaceGetArrays(0);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var welded = Weld(vertices);
        CheckTopology(vertices, welded, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        return CheckGrainCoordinates(welded, arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array(),
            arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array());
    }

    private static int[] Weld(Vector3[] vertices)
    {
        const float MicrometresPerMetre = 1_000_000;
        var positions = new Dictionary<Vector3I, int>();
        var welded = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = vertices[i] * MicrometresPerMetre;
            var key = new Vector3I(Mathf.RoundToInt(p.X), Mathf.RoundToInt(p.Y), Mathf.RoundToInt(p.Z));
            if (positions.TryAdd(key, positions.Count))
                welded[i] = positions.Count - 1;
            else
                welded[i] = positions[key];
        }
        return welded;
    }

    private static void CheckTopology(Vector3[] vertices, int[] welded, int[] indices)
    {
        var parents = Enumerable.Range(0, welded.Max() + 1).ToArray();
        var edges = new HashSet<(int From, int To)>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            Require((vertices[b] - vertices[a]).Cross(vertices[c] - vertices[a]).LengthSquared() > 1e-16f,
                $"Degenerate glove triangle at {i / 3}.");
            AddEdge(edges, parents, welded[a], welded[b]);
            AddEdge(edges, parents, welded[b], welded[c]);
            AddEdge(edges, parents, welded[c], welded[a]);
        }
        Require(edges.All(edge => edges.Contains((edge.To, edge.From))), "A glove has a boundary edge.");
        Require(parents.Select((_, i) => Component(parents, i)).Distinct().Count() == 1,
            "Expected one connected component for each glove.");
    }

    private static void AddEdge(HashSet<(int, int)> edges, int[] parents, int a, int b)
    {
        Require(edges.Add((a, b)), $"Overlapping faces or inconsistent winding at glove edge {a}–{b}.");
        parents[Component(parents, a)] = Component(parents, b);
    }

    private static int Component(int[] parents, int vertex)
    {
        while (parents[vertex] != vertex)
        {
            parents[vertex] = parents[parents[vertex]];
            vertex = parents[vertex];
        }
        return vertex;
    }

    private static HashSet<Vector3> CheckGrainCoordinates(int[] welded, Vector2[] xy, Vector2[] zRoughness)
    {
        Require(xy.Length == welded.Length && zRoughness.Length == welded.Length,
            "Every glove vertex needs material coordinates.");
        var canvas = new Dictionary<int, Vector3>();
        for (int i = 0; i < welded.Length; i++)
        {
            var grain = new Vector3(xy[i].X, xy[i].Y, zRoughness[i].X);
            Require(grain.IsFinite() && zRoughness[i].Y is > .60f and < .64f, $"Invalid leather finish at vertex {i}.");
            if (!canvas.TryAdd(welded[i], grain))
                Require(grain.DistanceTo(canvas[welded[i]]) < .0001f, $"Discontinuous glove grain at vertex {i}.");
        }
        Require(canvas.Values.Max(p => p.Z) - canvas.Values.Min(p => p.Z) > .20f, "The grain must cover the wrist and fingertips.");
        return canvas.Values.ToHashSet();
    }

    private static void CheckHandShapes(Skeleton3D rig)
    {
        var left = new KeeperArmSolver(rig, KeeperHand.Left);
        var right = new KeeperArmSolver(rig, KeeperHand.Right);
        var joints = new[] { "Digit", "Middle", "Tip", "Pad" };
        foreach (var grip in Enum.GetValues<KeeperGrip>())
        {
            left.Solve(left.RestPalm, grip, .018f, 0, 1, swimCup: .5f);
            right.Solve(right.RestPalm, grip, .018f, 0, 1, swimCup: .5f);
            for (int digit = 0; digit < 5; digit++)
                foreach (string joint in joints)
                {
                    string name = joint + digit;
                    Require(HandPoint(rig, name, true).DistanceTo(HandPoint(rig, name, false)) < .00025f,
                        $"The two {grip} poses disagree at {name}.");
                }
            if (grip == KeeperGrip.Relaxed) CheckRelaxedShape(rig);
        }
        CheckPinch(rig, right);
        CheckRestingWrist(rig, right);
    }

    private static void CheckRestingWrist(Skeleton3D rig, KeeperArmSolver arm)
    {
        foreach (var offset in new[] { new Vector3(0, -.30f, .23f), new Vector3(-.05f, -.16f, .12f) })
        {
            arm.Solve(arm.RestPalm.Translated(offset), KeeperGrip.Relaxed, 0, 0, 1, followForearm: true);
            var wrist = rig.GetBoneGlobalPose(rig.FindBone("HandR"));
            var elbow = rig.GetBoneGlobalPose(rig.FindBone("ForearmR")).Origin;
            Require(elbow.DirectionTo(wrist.Origin).Dot(wrist.Basis * Vector3.Forward) > .99f,
                "The relaxed hand must follow the forearm through its swing.");
        }
    }

    private static void CheckPinch(Skeleton3D rig, KeeperArmSolver arm)
    {
        foreach (float radius in new[] { .004f, .012f })
        {
            arm.Solve(arm.RestPalm, KeeperGrip.Pinch, radius, 0, 1);
            var index = rig.GetBoneGlobalPose(rig.FindBone("Pad0R")).Origin;
            var thumb = rig.GetBoneGlobalPose(rig.FindBone("Pad4R")).Origin;
            Require(((index + thumb) * .5f).DistanceTo(arm.RestPalm.Origin) < .001f &&
                Mathf.Abs(index.DistanceTo(thumb) * .5f - radius - .004f) < .001f,
                "The thumb and index must meet opposite faces of the pinched object.");
            var indexJoint = HandPoint(rig, "Middle0", false);
            var middleJoint = HandPoint(rig, "Middle1", false);
            Require(indexJoint.X > middleJoint.X + .014f, "The pinching index crossed the middle finger.");
        }
    }

    private static Vector3 HandPoint(Skeleton3D rig, string bone, bool left)
    {
        string suffix = left ? "L" : "R";
        var wrist = rig.GetBoneGlobalPose(rig.FindBone("Hand" + suffix));
        var point = wrist.AffineInverse() * rig.GetBoneGlobalPose(rig.FindBone(bone + suffix)).Origin;
        return left ? new(point.Y, point.X, -point.Z) : new(-point.X, -point.Y, -point.Z);
    }

    private static void CheckRelaxedShape(Skeleton3D rig)
    {
        var center = (HandPoint(rig, "Digit1", true) + HandPoint(rig, "Digit2", true)) * .5f;
        Require(Mathf.Abs(center.X) < .010f && center.Z is > .080f and < .105f,
            "The relaxed knuckles must line up with the wrist.");
        Require(HandPoint(rig, "Pad4", true).X > HandPoint(rig, "Digit0", true).X + .010f,
            "The relaxed thumb must clear the index knuckle.");
        for (int i = 0; i < 4; i++)
        {
            var first = HandPoint(rig, "Digit" + i, true).DirectionTo(HandPoint(rig, "Middle" + i, true));
            var last = HandPoint(rig, "Tip" + i, true).DirectionTo(HandPoint(rig, "Pad" + i, true));
            Require(first.Z > .88f && last.Z > .45f && last.Y > first.Y + .15f,
                $"Relaxed finger {i} must curl gently toward the palm.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
