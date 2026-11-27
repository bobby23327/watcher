using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastalSurgeCrests : IDisposable
{
    private const int MaximumDrops = 180;
    private const int FoamCards = 2;
    internal const int BodyStations = 23, BodySectors = 24;
    internal const int BodyVertices = 2 + BodyStations * BodySectors;
    private const int VerticesPerQuad = 4;
    private const int IndicesPerQuad = 6;
    private const int SelectedInstanceBase = CoastalSprayDrawCells.SheetCount * CoastalImpactGpu.SpraySlots + CoastalImpactGpu.SpraySlots;
    private readonly MultiMeshInstance3D _draw;
    private readonly CoastalCrestSelection _selection;
    private bool _hasRocks;
    internal Texture2D Selection => _selection.Texture;
    internal bool Visible => _draw.Visible;

    internal CoastalSurgeCrests(Surf owner, ShaderMaterial material, Texture2Drd history)
    {
        _selection = new CoastalCrestSelection(history);
        material.SetShaderParameter("crest_selection", _selection.Texture);
        material.SetShaderParameter("use_crest_selection", true);
        _draw = new MultiMeshInstance3D { Name = "SurgeCrests", Layers = owner.Layers, MaterialOverride = material,
            Multimesh = CreateBatch(owner.CustomAabb),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        owner.AddChild(_draw);
    }

    private static MultiMesh CreateBatch(Aabb bounds)
    {
        var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            CustomAabb = bounds, Mesh = BuildMesh(), InstanceCount = CoastalCrestSelection.Capacity };
        for (int slot = 0; slot < batch.InstanceCount; slot++)
        {
            batch.SetInstanceTransform(slot, Transform3D.Identity);
            batch.SetInstanceCustomData(slot, new Color(0, 0, SelectedInstanceBase + slot, 0));
        }
        return batch;
    }

    private static ArrayMesh BuildMesh()
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var vertices = new Vector3[BodyVertices + (MaximumDrops + FoamCards) * VerticesPerQuad];
        var corners = new Vector2[vertices.Length];
        Vector2[] quad = [Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down];
        for (int at = BodyVertices; at < corners.Length; at += VerticesPerQuad) quad.CopyTo(corners, at);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV2] = corners;
        arrays[(int)Mesh.ArrayType.Index] = CrestIndices();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static int[] CrestIndices()
    {
        var indices = new List<int>((BodyStations * BodySectors + MaximumDrops + FoamCards) * IndicesPerQuad);
        for (int sector = 0; sector < BodySectors; sector++)
        {
            int a = 1 + sector, b = 1 + (sector + 1) % BodySectors;
            indices.AddRange([0, a, b]);
            for (int station = 1; station < BodyStations; station++)
            {
                int c = a + BodySectors, d = b + BodySectors;
                indices.AddRange([a, c, d, a, d, b]);
                (a, b) = (c, d);
            }
            indices.AddRange([a, BodyVertices - 1, b]);
        }
        int[] triangles = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < (MaximumDrops + FoamCards) * IndicesPerQuad; i++)
            indices.Add(BodyVertices + (i / IndicesPerQuad) * VerticesPerQuad + triangles[i % IndicesPerQuad]);
        return indices.ToArray();
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        _hasRocks = Array.Exists(cells, c => c.Kind == CoastalImpactKind.Rock);
        _selection.Rebuild(cells);
    }

    internal void Advance(float clock, float activity, Vector3 eye, float tide, uint layers, double displaySeconds)
    {
        if (_draw.Layers != layers) _draw.Layers = layers;
        bool visible = activity > 0 && _hasRocks;
        if (_draw.Visible != visible) _draw.Visible = visible;
        if (visible) _selection.Select(eye, clock, tide, displaySeconds);
        else Suspend();
    }

    internal void Suspend() => _selection.Suspend();

    public void Dispose()
    {
        _selection.Dispose();
        _draw.QueueFree();
    }
}
