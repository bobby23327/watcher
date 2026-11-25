using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class ShoreSprayEdgeModels
{
    private const string Talus = "res://world/island/littoral/baked/outcrops.res";
    private const string Jetty = "res://world/harbour/models/broken_jetty.gltf";
    // Construction coordinates of the inshore splintered pile in model_source/foreshore.mjs.
    private static readonly Vector2 InshorePile = new(-1.22f, 4.67f);
    private const float PileFootprintRadius = 0.60f;

    internal static MeshInstance3D Rock()
    {
        var original = GD.Load<ArrayMesh>(Talus);
        var connected = FirstRock(AuthoringFaces(original));
        var stone = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/island/littoral/debris.gdshader") };
        return new MeshInstance3D { Mesh = Extract(original, connected.Contains), MaterialOverride = stone };
    }

    private static Vector3[] AuthoringFaces(ArrayMesh mesh)
    {
        using var data = new MeshDataTool();
        if (data.CreateFromSurface(mesh, 0) != Error.Ok)
            throw new InvalidOperationException("Cannot read the basalt talus.");
        var points = new Vector3[3 * data.GetFaceCount()];
        for (int triangle = 0; triangle < data.GetFaceCount(); triangle++)
        for (int corner = 0; corner < 3; corner++)
            points[triangle * 3 + corner] = data.GetVertex(data.GetFaceVertex(triangle, corner));
        return points;
    }

    private static HashSet<Vector3> FirstRock(Vector3[] faces)
    {
        if (faces.Length < 3) throw new InvalidOperationException("The baked basalt talus has no faces.");
        var points = new HashSet<Vector3> { faces[0] };
        int before;
        do
        {
            before = points.Count;
            for (int t = 0; t < faces.Length; t += 3)
            {
                if (!points.Contains(faces[t]) && !points.Contains(faces[t + 1]) && !points.Contains(faces[t + 2])) continue;
                points.Add(faces[t]);
                points.Add(faces[t + 1]);
                points.Add(faces[t + 2]);
            }
        } while (points.Count != before);
        return points;
    }

    internal static MeshInstance3D Pile()
    {
        var jetty = GD.Load<PackedScene>(Jetty).Instantiate<Node3D>();
        try
        {
            var posts = jetty.FindChildren("SplinteredPiles*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Single();
            bool Inshore(Vector3 p) => new Vector2(p.X, p.Z).DistanceTo(InshorePile) <= PileFootprintRadius;
            return new MeshInstance3D { Mesh = Extract((ArrayMesh)posts.Mesh, Inshore) };
        }
        finally { jetty.Free(); }
    }

    private static ArrayMesh Extract(ArrayMesh source, Predicate<Vector3> accepts)
    {
        var mesh = new ArrayMesh();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
            AppendSurface(mesh, source, s, accepts);
        if (mesh.GetSurfaceCount() == 0) throw new InvalidOperationException("The selected shoreline geometry is empty.");
        return mesh;
    }

    private static void AppendSurface(ArrayMesh target, ArrayMesh source, int surface, Predicate<Vector3> accepts)
    {
        using var data = new MeshDataTool();
        if (data.CreateFromSurface(source, surface) != Error.Ok)
            throw new InvalidOperationException("Cannot read baked shoreline triangles.");
        using var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        int accepted = 0;
        for (int face = 0; face < data.GetFaceCount(); face++)
        {
            int a = data.GetFaceVertex(face, 0), b = data.GetFaceVertex(face, 1), c = data.GetFaceVertex(face, 2);
            if (!accepts(data.GetVertex(a)) || !accepts(data.GetVertex(b)) || !accepts(data.GetVertex(c))) continue;
            AppendVertex(tool, data, a);
            AppendVertex(tool, data, b);
            AppendVertex(tool, data, c);
            accepted++;
        }
        if (accepted == 0) return;
        tool.SetMaterial(source.SurfaceGetMaterial(surface));
        tool.Commit(target);
    }

    private static void AppendVertex(SurfaceTool target, MeshDataTool source, int index)
    {
        target.SetNormal(source.GetVertexNormal(index));
        target.SetUV(source.GetVertexUV(index));
        target.SetColor(source.GetVertexColor(index));
        target.AddVertex(source.GetVertex(index));
    }
}
