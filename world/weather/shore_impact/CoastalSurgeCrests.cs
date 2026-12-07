using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastalSurgeCrests : IDisposable
{
    private const int MaximumDrops = 180;
    private const int FoamCards = 2;
    internal const int BodyStations = 23, BodySectors = 24;
    internal const int BodyVertices = 2 + BodyStations * BodySectors;
    private const int CompactStations = 14, CompactSectors = 14;
    private const int VerticesPerQuad = 4;
    private const int IndicesPerQuad = 6;
    private const int SelectedInstanceBase = CoastalSprayDrawCells.SheetCount * CoastalImpactGpu.SpraySlots + CoastalImpactGpu.SpraySlots;
    private readonly MultiMeshInstance3D _draw;
    private readonly CoastalCrestSelection _selection;
    private readonly int[] _drawSlots = new int[CoastalCrestSelection.Capacity];
    private int _slotCount;
    private bool _hasRocks;
    internal Texture2D Selection => _selection.Texture;
    internal bool Visible => _draw.Visible;
    internal bool HasRocks => _hasRocks;

    internal CoastalSurgeCrests(Surf owner, ShaderMaterial material, Texture2Drd history, bool compact)
    {
        _selection = new CoastalCrestSelection(history);
        material.SetShaderParameter("crest_selection", _selection.Texture);
        material.SetShaderParameter("use_crest_selection", true);
        _draw = new MultiMeshInstance3D { Name = "SurgeCrests", Layers = owner.Layers, MaterialOverride = material, Visible = false,
            Multimesh = CreateBatch(owner.CustomAabb, compact),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        owner.AddChild(_draw);
    }

    private static MultiMesh CreateBatch(Aabb bounds, bool compact) => new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        UseCustomData = true, CustomAabb = bounds, Mesh = BuildMesh(compact) };

    private static ArrayMesh BuildMesh(bool compact)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        var vertices = new Vector3[BodyVertices + (MaximumDrops + FoamCards) * VerticesPerQuad];
        var corners = new Vector2[vertices.Length];
        Vector2[] quad = [Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down];
        for (int at = BodyVertices; at < corners.Length; at += VerticesPerQuad) quad.CopyTo(corners, at);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV2] = corners;
        arrays[(int)Mesh.ArrayType.Index] = CrestIndices(compact ? CompactStations : BodyStations, compact ? CompactSectors : BodySectors);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static int[] CrestIndices(int stations, int sectors)
    {
        var indices = new List<int>((stations * sectors + MaximumDrops + FoamCards) * IndicesPerQuad);
        for (int side = 0; side < sectors; side++) AppendBodyMeridian(indices, side, stations, sectors);
        int[] triangles = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < (MaximumDrops + FoamCards) * IndicesPerQuad; i++)
            indices.Add(BodyVertices + (i / IndicesPerQuad) * VerticesPerQuad + triangles[i % IndicesPerQuad]);
        return indices.ToArray();
    }

    private static void AppendBodyMeridian(List<int> indices, int side, int stations, int sectors)
    {
        // Keep the source atlas vertex IDs and both caps while joining fewer rings and sectors.
        int sector = side * BodySectors / sectors;
        int next = ((side + 1) % sectors) * BodySectors / sectors;
        int a = 1 + sector, b = 1 + next;
        indices.AddRange([0, a, b]);
        for (int i = 1; i < stations; i++)
        {
            int station = Mathf.RoundToInt(i * (BodyStations - 1f) / (stations - 1f));
            int row = 1 + station * BodySectors;
            int c = row + sector, d = row + next;
            indices.AddRange([a, c, d, a, d, b]);
            (a, b) = (c, d);
        }
        indices.AddRange([a, BodyVertices - 1, b]);
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        Suspend();
        _hasRocks = Array.Exists(cells, c => c.Kind == CoastalImpactKind.Rock);
        _selection.Rebuild(cells);
    }

    internal void Advance(float clock, float activity, Vector3 eye, float tide, uint layers, double displaySeconds)
    {
        if (_draw.Layers != layers) _draw.Layers = layers;
        if (activity <= 0 || !_hasRocks) { Suspend(); return; }
        Span<int> potential = stackalloc int[CoastalCrestSelection.Capacity];
        int count = _selection.CopyPotentialSlots(new(eye.X, eye.Z), potential);
        // Fading slots use the same view buckets and range cutoff as new strikes.
        if (count == 0) { Suspend(); return; }
        if (!_draw.Visible) _draw.Show();
        _selection.Select(eye, clock, tide, displaySeconds);
        UpdateDrawSlots(potential[..count]);
    }

    private void UpdateDrawSlots(ReadOnlySpan<int> potential)
    {
        int count = potential.Length;
        if (potential.SequenceEqual(_drawSlots.AsSpan(0, _slotCount))) return;
        potential.CopyTo(_drawSlots);
        _slotCount = count;
        var batch = _draw.Multimesh;
        int visible = batch.VisibleInstanceCount;
        batch.InstanceCount = count;
        if (visible >= 0) batch.VisibleInstanceCount = Math.Min(visible, count);
        for (int i = 0; i < count; i++)
        {
            batch.SetInstanceTransform(i, Transform3D.Identity);
            batch.SetInstanceCustomData(i, new Color(0, 0, SelectedInstanceBase + _drawSlots[i], 0));
        }
    }

    internal void Suspend()
    {
        if (_draw.Visible) _draw.Hide();
        _selection.Suspend();
    }

    public void Dispose()
    {
        _selection.Dispose();
        _draw.QueueFree();
    }
}
