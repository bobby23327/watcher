using Godot;
using System;
using System.Linq;

internal static class SkylightAtlas
{
    private sealed record Chart(NodePath Path, ArrayMesh Mesh, Transform3D Transform, bool Unwrapped);

    internal static TerrainSkylightData Bake(TerrainSkylight setup, SkylightVisibility visibility)
    {
        if (!float.IsFinite(setup.TexelMeters) || setup.TexelMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(setup.TexelMeters));
        var charts = setup.Resolve(setup.ReceiverRoots).Select(mesh => PrepareChart(setup, mesh)).ToArray();
        using var layout = Geometry2D.MakeAtlas(charts.Select(c => (Vector2)c.Mesh.LightmapSizeHint).ToArray());
        var offsets = layout["points"].AsVector2Array();
        var size = layout["size"].AsVector2I();
        using var image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.R8);
        image.Fill(Colors.White);
        var data = new TerrainSkylightData();
        for (int i = 0; i < charts.Length; i++)
            BakeChart(data, image, charts[i], (Vector2I)offsets[i], size, visibility);
        data.VisibilityAtlas = ImageTexture.CreateFromImage(image);
        return data;
    }

    private static Chart PrepareChart(TerrainSkylight setup, MeshInstance3D node)
    {
        var path = setup.Terrain.GetPathTo(node);
        var mesh = node.Mesh as ArrayMesh ?? throw new InvalidOperationException($"{path} needs an ArrayMesh.");
        if (mesh.LightmapSizeHint.X > 0 && mesh.LightmapSizeHint.Y > 0)
            return new(path, mesh, node.GlobalTransform, false);
        if (mesh.ShadowMesh != null)
            throw new InvalidOperationException($"Generate lightmap UVs on import for {path} to retain its shadow mesh and LODs.");
        var result = (ArrayMesh)mesh.Duplicate();
        var status = result.LightmapUnwrap(node.GlobalTransform, setup.TexelMeters);
        if (status != Error.Ok) throw new InvalidOperationException($"Could not unwrap {path}: {status}.");
        return new(path, result, node.GlobalTransform, true);
    }

    private static void BakeChart(TerrainSkylightData data, Image atlas, Chart chart, Vector2I offset,
        Vector2I atlasSize, SkylightVisibility visibility)
    {
        var size = chart.Mesh.LightmapSizeHint;
        GD.Print($"Baking skylight {chart.Path} at {size}...");
        var raster = new SkylightRaster(size, visibility);
        using var image = raster.Draw(chart.Mesh, chart.Transform);
        atlas.BlitRect(image, new Rect2I(Vector2I.Zero, size), offset);
        data.Charts.Add(chart.Path, new Rect2((Vector2)offset / (Vector2)atlasSize, (Vector2)size / (Vector2)atlasSize));
        if (!chart.Unwrapped) return;
        for (int i = 0; i < chart.Mesh.GetSurfaceCount(); i++) chart.Mesh.SurfaceSetMaterial(i, null);
        data.UnwrappedMeshes.Add(chart.Path, chart.Mesh);
    }
}
