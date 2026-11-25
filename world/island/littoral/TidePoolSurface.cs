using Godot;
using System;
using System.Collections.Generic;

internal sealed class TidePoolSurface
{
    private const string SurfaceShader = "res://world/island/littoral/tide_pool_surface.gdshader";
    private const int BeforeOcean = -1;
    private readonly List<Vector3> _bed = new();
    private readonly List<Vector2> _cellCenters = new();
    private readonly byte[] _barriers;
    private readonly Vector2I _size;
    private const int Channels = 2;
    private readonly Rect2 _bounds;
    private readonly Vector2 _cellSize;
    private float _maxLevel = float.NegativeInfinity;

    private TidePoolSurface(Image barriers, Rect2 bounds)
    {
        ArgumentNullException.ThrowIfNull(barriers);
        if (barriers.IsEmpty() || barriers.GetFormat() != Image.Format.Rgh)
            throw new ArgumentException("The tide-pool surface requires an RG16F barrier survey.", nameof(barriers));
        if (!bounds.Position.IsFinite() || !bounds.Size.IsFinite() || !bounds.HasArea())
            throw new ArgumentOutOfRangeException(nameof(bounds));
        _barriers = barriers.GetData();
        _size = barriers.GetSize();
        _bounds = bounds;
        _cellSize = bounds.Size / (Vector2)_size;
    }

    internal static ShaderMaterial Attach(MeshInstance3D shelf, Node3D sea, Image barrierMap, Rect2 coastBounds)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        ArgumentNullException.ThrowIfNull(sea);
        if (shelf.Mesh == null || shelf.Mesh.GetSurfaceCount() == 0)
            throw new ArgumentException("A retained pool requires a rendered sediment mesh.", nameof(shelf));
        var builder = new TidePoolSurface(barrierMap, coastBounds);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(SurfaceShader), RenderPriority = BeforeOcean };
        if (material.Shader == null) throw new InvalidOperationException($"Missing tidal surface shader {SurfaceShader}.");
        var coastFromShelf = sea.GlobalTransform.AffineInverse() * shelf.GlobalTransform;
        for (int i = 0; i < shelf.Mesh.GetSurfaceCount(); i++)
            builder.AddSurface(shelf.Mesh, i, coastFromShelf);
        if (builder._bed.Count > 0)
            builder.AttachMesh(shelf, coastFromShelf.AffineInverse(), material);
        return material;
    }

    private void AddSurface(Mesh mesh, int surface, Transform3D coastFromShelf)
    {
        using var data = mesh.SurfaceGetArrays(surface);
        var vertices = data[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var indexData = data[(int)Mesh.ArrayType.Index];
        var indices = indexData.VariantType == Variant.Type.Nil ? Array.Empty<int>() : indexData.AsInt32Array();
        for (int i = 0; i < vertices.Length; i++) vertices[i] = coastFromShelf * vertices[i];
        int count = indices.Length == 0 ? vertices.Length : indices.Length;
        if (count % 3 != 0) throw new ArgumentException("Sediment faces must be triangles.", nameof(mesh));
        for (int i = 0; i < count; i += 3)
        {
            if (indices.Length == 0) AddTriangle(vertices[i], vertices[i + 1], vertices[i + 2]);
            else AddTriangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
        }
    }

    private Vector2I Cell(Vector3 position) =>
        (Vector2I)((new Vector2(position.X, position.Z) - _bounds.Position) / _cellSize).Floor();

    private void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        var low = Cell(a.Min(b).Min(c)).Max(Vector2I.Zero);
        var high = Cell(a.Max(b).Max(c)).Min(_size - Vector2I.One);
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            int offset = (z * _size.X + x) * Channels * sizeof(ushort);
            if ((float)BitConverter.ToHalf(_barriers, offset + sizeof(ushort)) <= 0) continue;
            // A shelf triangle can cross two basins. Each copy belongs to one cell and one horizontal level.
            var center = _bounds.Position + (new Vector2(x, z) + Vector2.One * 0.5f) * _cellSize;
            _bed.Add(a); _bed.Add(b); _bed.Add(c);
            _cellCenters.Add(center); _cellCenters.Add(center); _cellCenters.Add(center);
            _maxLevel = Mathf.Max(_maxLevel, (float)BitConverter.ToHalf(_barriers, offset));
        }
    }

    private void AttachMesh(MeshInstance3D shelf, Transform3D shelfFromCoast, ShaderMaterial material)
    {
        using var data = new Godot.Collections.Array();
        data.Resize((int)Mesh.ArrayType.Max);
        data[(int)Mesh.ArrayType.Vertex] = _bed.ToArray();
        data[(int)Mesh.ArrayType.TexUV] = _cellCenters.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data);
        var aabb = mesh.GetAabb();
        mesh.CustomAabb = aabb.Expand(new Vector3(aabb.Position.X, _maxLevel, aabb.Position.Z));
        shelf.AddChild(new MeshInstance3D
        {
            Name = "TidePoolSurface", Mesh = mesh, MaterialOverride = material,
            Transform = shelfFromCoast, Layers = shelf.Layers,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled
        });
    }
}
