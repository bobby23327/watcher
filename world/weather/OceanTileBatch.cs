using Godot;
using System;

internal sealed class OceanTileBatch
{
    private const int InstanceFloats = 16, CustomDataOffset = 12;
    private readonly float[] _instances = new float[OceanTileLayout.TileCount * InstanceFloats];
    internal MultiMesh Mesh { get; } = new()
    {
        Mesh = CreateTile(),
        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
        UseCustomData = true,
        InstanceCount = OceanTileLayout.TileCount
    };

    internal OceanTileBatch()
    {
        for (int offset = 0; offset < _instances.Length; offset += InstanceFloats)
            _instances[offset] = _instances[offset + 5] = _instances[offset + 10] = 1f;
    }

    internal void Publish(OceanTileLayout layout)
    {
        int offset = CustomDataOffset;
        for (int level = 0; level < OceanTileLayout.LevelCount; level++)
        {
            var outer = layout.Window(level);
            if (level == 0) WriteTiles(outer.Position, outer.End, level, ref offset);
            else WriteRing(outer, layout.Window(level - 1), level, ref offset);
        }
        if (offset != _instances.Length + CustomDataOffset)
            throw new InvalidOperationException("The ocean clipmap exceeded its tile capacity.");
        Mesh.Buffer = _instances;
    }

    private void WriteRing(Rect2I outer, Rect2I inner, int level, ref int offset)
    {
        WriteTiles(outer.Position, new(outer.End.X, inner.Position.Y), level, ref offset);
        WriteTiles(new(outer.Position.X, inner.End.Y), outer.End, level, ref offset);
        WriteTiles(new(outer.Position.X, inner.Position.Y), new(inner.Position.X, inner.End.Y), level, ref offset);
        WriteTiles(new(inner.End.X, inner.Position.Y), new(outer.End.X, inner.End.Y), level, ref offset);
    }

    private void WriteTiles(Vector2I start, Vector2I end, int level, ref int offset)
    {
        int stride = OceanTileLayout.TileCells << level;
        for (int z = start.Y; z < end.Y; z += stride)
        for (int x = start.X; x < end.X; x += stride)
        {
            _instances[offset] = x;
            _instances[offset + 1] = z;
            _instances[offset + 2] = 1 << level;
            _instances[offset + 3] = level + 1;
            offset += InstanceFloats;
        }
    }

    private static ArrayMesh CreateTile()
    {
        const int Side = OceanTileLayout.TileCells + 1;
        var points = new Vector3[Side * Side];
        var normals = new Vector3[points.Length];
        var indices = new int[OceanTileLayout.TileCells * OceanTileLayout.TileCells * 6];
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            points[z * Side + x] = new(x, 0f, z);
            normals[z * Side + x] = Vector3.Up;
            if (x < Side - 1 && z < Side - 1) WriteCell(indices, x, z, Side);
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = points;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static void WriteCell(int[] indices, int x, int z, int side)
    {
        int i = (z * (side - 1) + x) * 6;
        int top = z * side + x, bottom = top + side;
        indices[i] = top;
        indices[i + 1] = top + 1;
        indices[i + 2] = bottom;
        indices[i + 3] = bottom + 1;
        indices[i + 4] = bottom;
        indices[i + 5] = top + 1;
    }
}
