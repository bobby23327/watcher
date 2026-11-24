using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Each piece is rigidly skinned to one bone so rolling hundreds of pebbles still takes one mesh.
internal sealed class StrandlineBake
{
    private readonly record struct Piece(ShoreBody.MaterialKind Kind, Basis Frame);
    private readonly List<Piece> _pieces = new();
    private readonly Dictionary<ShoreBody.MaterialKind, FlotationProfile> _responses = new()
    {
        [ShoreBody.MaterialKind.Pebble] = GD.Load<FlotationProfile>("res://world/island/littoral/pebble.tres"),
        [ShoreBody.MaterialKind.Shell] = GD.Load<FlotationProfile>("res://world/island/littoral/shell.tres"),
        [ShoreBody.MaterialKind.Driftwood] = GD.Load<FlotationProfile>("res://world/island/littoral/branch.tres"),
        [ShoreBody.MaterialKind.Plank] = GD.Load<FlotationProfile>("res://world/island/littoral/board.tres")
    };
    internal readonly MeshBuilder Surface = new();

    internal void Begin(ShoreBody.MaterialKind kind, Vector3 axis)
    {
        Surface.BindRigidBone(_pieces.Count);
        var along = axis.Normalized();
        var cross = along.Cross(Vector3.Up).Normalized();
        _pieces.Add(new(kind, new Basis(along, cross.Cross(along), cross)));
    }

    internal PackedScene Pack()
    {
        var root = new Strandline { Name = "ShingleAndWrack" };
        try
        {
            var mesh = Surface.Commit();
            var groups = BoneVertices(mesh);
            for (int i = 0; i < _pieces.Count; i++) AddBody(root, i, groups[i]);
            var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/island/littoral/debris.gdshader") };
            var skin = new MeshInstance3D { Name = "Deposits", Mesh = mesh, MaterialOverride = material, Skeleton = ".." };
            root.AddChild(skin);
            skin.Owner = root;
            var scene = new PackedScene();
            if (scene.Pack(root) != Error.Ok) throw new InvalidOperationException("Could not pack the strandline.");
            return scene;
        }
        finally { root.Free(); }
    }

    private List<Vector3>[] BoneVertices(ArrayMesh mesh)
    {
        var arrays = mesh.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var groups = _pieces.Select(_ => new List<Vector3>()).ToArray();
        for (int i = 0; i < points.Length; i++) groups[bones[4 * i]].Add(points[i]);
        return groups;
    }

    private void AddBody(Strandline root, int index, List<Vector3> points)
    {
        var piece = _pieces[index];
        var basis = piece.Frame;
        var vertices = points.Distinct().Select(p => basis.Inverse() * p).ToArray();
        var box = new Aabb(vertices[0], Vector3.Zero);
        foreach (var point in vertices) box = box.Expand(point);
        var pose = new Transform3D(basis, basis * box.GetCenter());
        var name = $"{piece.Kind}{index}";
        root.AddBone(name);
        root.SetBoneRest(index, pose);
        root.ResetBonePose(index);
        var body = new ShoreBody { Name = name, Transform = pose, Kind = piece.Kind, Response = _responses[piece.Kind],
            HalfSize = box.Size * 0.5f, Freeze = true, CollisionLayer = 0, CollisionMask = 1, ContinuousCd = true };
        var hull = new ConvexPolygonShape3D { Points = vertices.Select(p => p - box.GetCenter()).ToArray(), Margin = 0.002f };
        var collision = new CollisionShape3D { Name = "Hull", Shape = hull };
        root.AddChild(body);
        body.Owner = root;
        body.AddChild(collision);
        collision.Owner = root;
    }
}
