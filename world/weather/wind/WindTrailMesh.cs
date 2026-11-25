using Godot;
using System;

internal static class WindTrailMesh
{
    private const int BonesPerVertex = 4;
    private const int VerticesPerRow = 2;
    private const int IndicesPerQuad = 6;

    public static (ArrayMesh Geometry, Skin Bindings) Build(int sections, int subdivisions)
    {
        int rows = sections * subdivisions + 1;
        int vertices = rows * VerticesPerRow;
        var positions = new Vector3[vertices];
        var uv = new Vector2[vertices];
        var bones = new int[vertices * BonesPerVertex];
        var weights = new float[bones.Length];
        for (int row = 0; row < rows; row++)
        {
            WriteRow(row, rows, positions, uv);
            WriteBindings((float)row / subdivisions, sections, row * VerticesPerRow, bones, weights);
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.Bones] = bones;
        arrays[(int)Mesh.ArrayType.Weights] = weights;
        arrays[(int)Mesh.ArrayType.Index] = QuadIndices(rows);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return (mesh, BindSkin(sections));
    }

    private static void WriteRow(int row, int rowCount, Vector3[] vertices, Vector2[] uv)
    {
        int vertex = row * VerticesPerRow;
        float along = (float)row / (rowCount - 1);
        vertices[vertex] = new Vector3(-0.5f, 0, along);
        vertices[vertex + 1] = new Vector3(0.5f, 0, along);
        uv[vertex] = new Vector2(0, along);
        uv[vertex + 1] = new Vector2(1, along);
    }

    private static void WriteBindings(float age, int sections, int vertex, int[] bones, float[] weights)
    {
        int section = Math.Min((int)age, sections - 1);
        float t = age - section, u = 1 - t;
        // Positive cubic B-spline weights fit Godot's packed GPU skin data.
        var cubic = new Vector4(u * u * u, 4 - 6 * t * t + 3 * t * t * t,
            4 - 6 * u * u + 3 * u * u * u, t * t * t) / 6;
        for (int i = 0; i < BonesPerVertex; i++)
        {
            int offset = vertex * BonesPerVertex + i;
            bones[offset] = bones[offset + BonesPerVertex] = Math.Clamp(section + i - 1, 0, sections);
            weights[offset] = weights[offset + BonesPerVertex] = cubic[i];
        }
    }

    private static int[] QuadIndices(int rowCount)
    {
        var indices = new int[(rowCount - 1) * IndicesPerQuad];
        for (int row = 0; row < rowCount - 1; row++)
        {
            int vertex = row * VerticesPerRow, index = row * IndicesPerQuad;
            indices[index] = vertex;
            indices[index + 1] = vertex + 1;
            indices[index + 2] = vertex + 2;
            indices[index + 3] = vertex + 1;
            indices[index + 4] = vertex + 3;
            indices[index + 5] = vertex + 2;
        }
        return indices;
    }

    private static Skin BindSkin(int sections)
    {
        var skin = new Skin();
        for (int section = 0; section <= sections; section++) skin.AddBind(section, Transform3D.Identity);
        return skin;
    }
}
