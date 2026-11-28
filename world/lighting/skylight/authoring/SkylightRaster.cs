using Godot;
using System;

internal sealed class SkylightRaster(Vector2I size, SkylightVisibility sky)
{
    private const int PaddingTexels = 2;
    private readonly byte[] _texels = new byte[checked(size.X * size.Y)];
    private readonly bool[] _covered = new bool[checked(size.X * size.Y)];

    private readonly record struct Vertex(Vector2 Uv, Vector3 Position, Vector3 Normal);

    internal Image Draw(ArrayMesh mesh, Transform3D transform)
    {
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            if (mesh.SurfaceGetPrimitiveType(i) != Mesh.PrimitiveType.Triangles)
                throw new InvalidOperationException($"{mesh.ResourceName} needs triangle surfaces.");
            using var arrays = mesh.SurfaceGetArrays(i);
            DrawSurface(arrays, transform);
        }
        FillPadding();
        return Image.CreateFromData(size.X, size.Y, false, Image.Format.R8, _texels);
    }

    private void DrawSurface(Godot.Collections.Array arrays, Transform3D transform)
    {
        var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var uv = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
        if (positions.Length == 0 || uv.Length != positions.Length || normals.Length != positions.Length)
            throw new InvalidOperationException("Skylight charts require positions, normals and UV2 for every vertex.");
        var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var normalFrame = transform.Basis.Inverse().Transposed();
        var vertices = new Vertex[positions.Length];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new(uv[i] * (Vector2)size, transform * positions[i], (normalFrame * normals[i]).Normalized());
        if (indices.Length == 0)
            for (int i = 0; i < vertices.Length; i += 3) DrawTriangle(vertices[i], vertices[i + 1], vertices[i + 2]);
        else
            for (int i = 0; i < indices.Length; i += 3) DrawTriangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
    }

    private void DrawTriangle(Vertex a, Vertex b, Vertex c)
    {
        var ab = b.Uv - a.Uv;
        var ac = c.Uv - a.Uv;
        float determinant = ab.Cross(ac);
        if (Mathf.IsZeroApprox(determinant)) return;
        var face = (c.Position - a.Position).Cross(b.Position - a.Position).Normalized();
        if (face.Dot(a.Normal + b.Normal + c.Normal) < 0f) face = -face;
        var low = ((Vector2I)a.Uv.Min(b.Uv).Min(c.Uv).Floor()).Max(Vector2I.Zero);
        var high = ((Vector2I)a.Uv.Max(b.Uv).Max(c.Uv).Ceil()).Min(size - Vector2I.One);
        bool sampled = false;
        for (int y = low.Y; y <= high.Y; y++)
        for (int x = low.X; x <= high.X; x++)
        {
            var offset = new Vector2(x + 0.5f, y + 0.5f) - a.Uv;
            float u = offset.Cross(ac) / determinant;
            float v = ab.Cross(offset) / determinant;
            if (u < 0f || v < 0f || u + v > 1f) continue;
            Store(x + y * size.X, a, b, c, u, v, face);
            sampled = true;
        }
        if (sampled) return;
        var center = (Vector2I)((a.Uv + b.Uv + c.Uv) / 3f).Floor();
        center = center.Clamp(Vector2I.Zero, size - Vector2I.One);
        int index = center.X + center.Y * size.X;
        if (!_covered[index]) Store(index, a, b, c, 1f / 3f, 1f / 3f, face);
    }

    private void Store(int index, Vertex a, Vertex b, Vertex c, float u, float v, Vector3 face)
    {
        float w = 1f - u - v;
        var point = w * a.Position + u * b.Position + v * c.Position;
        var normal = (w * a.Normal + u * b.Normal + v * c.Normal).Normalized();
        _texels[index] = sky.Sample(point, normal, face);
        _covered[index] = true;
    }

    private void FillPadding()
    {
        if (Array.IndexOf(_covered, true) < 0) throw new InvalidOperationException("Skylight UV2 chart is empty.");
        for (int pass = 0; pass < PaddingTexels; pass++)
        {
            var previous = (bool[])_covered.Clone();
            for (int y = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++)
            {
                int index = x + y * size.X;
                if (previous[index]) continue;
                CopyNeighbour(previous, x, y, index);
            }
        }
        for (int i = 0; i < _texels.Length; i++)
            if (!_covered[i]) _texels[i] = 255;
    }

    private void CopyNeighbour(bool[] covered, int x, int y, int index)
    {
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int px = x + dx, py = y + dy;
            if (px < 0 || py < 0 || px >= size.X || py >= size.Y) continue;
            int from = px + py * size.X;
            if (!covered[from]) continue;
            _texels[index] = _texels[from];
            _covered[index] = true;
            return;
        }
    }
}
