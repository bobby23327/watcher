using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperGloveMeshTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var keeper = GD.Load<PackedScene>("res://game/keeper/keeper.glb").Instantiate<Node3D>();
        Root.AddChild(keeper);
        var rig = keeper.GetNode<Skeleton3D>("Skeleton3D");
        var uniform = rig.GetNode<MeshInstance3D>("Uniform").Mesh;
        int surface = Enumerable.Range(0, uniform.GetSurfaceCount()).Single(i =>
            uniform.SurfaceGetMaterial(i) is ShaderMaterial material &&
            material.GetShaderParameter("spatial_leather").AsBool());
        var arrays = uniform.SurfaceGetArrays(surface);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        CheckTopology(vertices, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        CheckGrainCoordinates(rig, vertices, arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array(),
            arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array());
        keeper.Free();
        GD.Print("Both keeper gloves are closed, connected surfaces with continuous rest-space grain.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckTopology(Vector3[] vertices, int[] indices)
    {
        var parents = Enumerable.Range(0, vertices.Length).ToArray();
        var edges = new HashSet<(int From, int To)>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            Require((vertices[b] - vertices[a]).Cross(vertices[c] - vertices[a]).LengthSquared() > 1e-16f,
                $"Degenerate glove triangle at {i / 3}.");
            AddEdge(edges, parents, a, b);
            AddEdge(edges, parents, b, c);
            AddEdge(edges, parents, c, a);
        }
        Require(edges.All(edge => edges.Contains((edge.To, edge.From))), "A glove has a boundary edge.");
        Require(parents.Select((_, i) => Component(parents, i)).Distinct().Count() == 2,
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

    private static void CheckGrainCoordinates(Skeleton3D rig, Vector3[] vertices, Vector2[] xy, Vector2[] zRoughness)
    {
        var left = rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, "HandL")).Origin;
        var right = rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, "HandR")).Origin;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 wrist = vertices[i].X < 0 ? left : right;
            var grain = new Vector3(xy[i].X, xy[i].Y, zRoughness[i].X);
            Require(grain.DistanceTo(vertices[i] - wrist) < .0001f, $"Discontinuous glove grain at vertex {i}.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
