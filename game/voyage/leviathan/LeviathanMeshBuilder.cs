using Godot;
using System;
using System.Collections.Generic;

internal static class LeviathanMeshBuilder
{
    internal const float LengthMeters = 38f;
    internal const float HalfLength = LengthMeters * 0.5f;
    private const int BodySides = 24;
    private const int PectoralSides = 8;
    private const int FlukeSides = 10;
    private static readonly Color Dorsum = new(0.075f, 0.095f, 0.110f);
    private static readonly Color Flank = new(0.145f, 0.157f, 0.155f);
    private static readonly Color Ventrum = new(0.24f, 0.27f, 0.28f);

    private readonly record struct BodySection(float Z, float CenterY, float Width, float Crown, float Keel);
    private readonly record struct FinSection(float X, float Y, float LeadingZ, float TrailingZ, float Thickness);

    private static readonly BodySection[] Body =
    [
        new(-19.00f,  0.22f, 0.86f, 1.38f, 0.62f), new(-18.72f,  0.24f, 1.56f, 2.22f, 1.05f),
        new(-18.18f,  0.24f, 2.02f, 2.66f, 1.44f), new(-17.45f,  0.22f, 2.25f, 2.84f, 1.72f),
        new(-16.55f,  0.19f, 2.36f, 2.94f, 1.92f), new(-15.45f,  0.15f, 2.42f, 2.96f, 2.08f),
        new(-14.12f,  0.11f, 2.45f, 2.90f, 2.20f), new(-12.63f,  0.08f, 2.48f, 2.81f, 2.28f),
        new(-11.25f,  0.06f, 2.50f, 2.70f, 2.34f), new(-10.35f,  0.04f, 2.52f, 2.64f, 2.37f),
        new( -9.78f,  0.03f, 2.54f, 2.60f, 2.38f), new( -9.24f,  0.01f, 2.58f, 2.58f, 2.39f),
        new( -8.48f, -0.01f, 2.64f, 2.56f, 2.41f), new( -7.44f, -0.04f, 2.72f, 2.54f, 2.46f),
        new( -6.15f, -0.06f, 2.75f, 2.50f, 2.51f), new( -4.60f, -0.05f, 2.67f, 2.46f, 2.46f),
        new( -3.72f, -0.04f, 2.59f, 2.43f, 2.38f), new( -2.87f, -0.04f, 2.50f, 2.40f, 2.30f),
        new( -2.02f, -0.03f, 2.39f, 2.35f, 2.20f), new( -1.20f, -0.02f, 2.28f, 2.30f, 2.10f),
        new( -0.30f, -0.01f, 2.16f, 2.22f, 1.96f), new(  0.60f,  0.01f, 2.03f, 2.14f, 1.82f),
        new(  1.38f,  0.02f, 1.90f, 2.05f, 1.70f), new(  2.16f,  0.04f, 1.77f, 1.96f, 1.58f),
        new(  2.86f,  0.06f, 1.66f, 1.86f, 1.49f), new(  3.56f,  0.09f, 1.56f, 1.77f, 1.40f),
        new(  4.59f,  0.10f, 1.39f, 1.60f, 1.25f), new(  5.35f,  0.09f, 1.29f, 1.51f, 1.13f),
        new(  6.35f,  0.08f, 1.18f, 1.38f, 1.01f), new(  7.12f,  0.05f, 1.10f, 1.29f, 0.93f),
        new(  8.15f,  0.01f, 0.98f, 1.17f, 0.84f), new(  9.18f, -0.05f, 0.88f, 1.03f, 0.77f),
        new( 10.08f, -0.10f, 0.81f, 0.91f, 0.69f), new( 11.02f, -0.15f, 0.74f, 0.81f, 0.62f),
        new( 12.04f, -0.21f, 0.70f, 0.71f, 0.55f), new( 13.19f, -0.26f, 0.66f, 0.61f, 0.48f),
        new( 14.47f, -0.31f, 0.63f, 0.51f, 0.41f), new( 15.51f, -0.34f, 0.61f, 0.40f, 0.35f),
        new( 16.70f, -0.35f, 0.47f, 0.24f, 0.25f),
    ];

    private static readonly FinSection[] Pectoral =
    [
        new(1.55f, -1.25f, -8.70f, -4.15f, 0.46f), new(2.65f, -1.42f, -8.55f, -3.70f, 0.42f),
        new(3.70f, -1.72f, -7.85f, -3.25f, 0.34f), new(4.65f, -2.08f, -6.75f, -2.95f, 0.25f),
        new(5.30f, -2.38f, -5.45f, -2.85f, 0.14f), new(5.68f, -2.56f, -4.25f, -3.10f, 0.04f),
    ];

    private static readonly FinSection[] FlukeHalf =
    [
        new(0.00f, -0.35f, 14.95f, 17.50f, 0.40f), new(0.68f, -0.34f, 14.65f, 18.45f, 0.46f),
        new(1.62f, -0.26f, 14.10f, 19.05f, 0.46f), new(2.68f, -0.16f, 14.35f, 18.88f, 0.39f),
        new(3.84f, -0.04f, 14.90f, 18.45f, 0.31f), new(4.88f,  0.10f, 15.65f, 18.08f, 0.22f),
        new(5.68f,  0.24f, 16.60f, 18.12f, 0.14f), new(6.18f,  0.34f, 17.52f, 18.20f, 0.08f),
        new(6.40f,  0.40f, 18.06f, 18.22f, 0.03f),
    ];

    internal static ArrayMesh Build()
    {
        var data = new MeshData();
        AddBody(data);
        AddPectoral(data, -1f);
        AddPectoral(data, 1f);
        AddFlukes(data);
        return data.Finish();
    }

    private static void AddBody(MeshData data)
    {
        int first = data.Count;
        foreach (BodySection section in Body)
        {
            for (int side = 0; side <= BodySides; side++)
            {
                float angle = (side % BodySides) * Mathf.Tau / BodySides;
                float vertical = -Mathf.Cos(angle);
                Vector3 point = BodyPoint(section, Mathf.Sin(angle), vertical);
                data.Vertex(point, (float)side / BodySides, Pigment(point, vertical));
            }
        }
        var nose = new Vector3(0f, Body[0].CenterY, Body[0].Z);
        var tail = new Vector3(0f, Body[^1].CenterY, Body[^1].Z);
        data.Tube(first, Body.Length, BodySides, nose, tail, reverse: false);
    }

    private static Vector3 BodyPoint(BodySection section, float across, float vertical)
    {
        float z = section.Z;
        float head = 1f - Mathf.SmoothStep(-14.5f, -7.6f, z);
        float shape = Mathf.Lerp(1f, 0.65f, head);
        float height = vertical >= 0f ? section.Crown : section.Keel;
        float x = SquaredOval(across, shape) * section.Width;
        float y = section.CenterY + SquaredOval(vertical, shape) * height;
        float jaw = 1f - Mathf.SmoothStep(-10.6f, -8.05f, z);
        float lip = vertical + 0.48f + 0.075f * Mathf.Sin((z + 18f) * 0.39f);
        float groove = 0.11f * Bell(lip, 0.13f) + 0.22f * (1f - Mathf.SmoothStep(-0.76f, -0.48f, vertical));
        float orbit = 0.19f * Bell(z + 9.78f, 0.48f) * Bell(vertical + 0.25f, 0.18f);
        x *= 1f - jaw * groove - orbit;
        float blowhole = Bell(z + 17.65f, 0.52f) * Bell(across - 0.26f, 0.21f);
        y += DorsalKnuckles(z) * Mathf.Pow(Mathf.Max(0f, vertical), 16f) - 0.36f * Mathf.Max(0f, vertical) * blowhole;
        return new(x, y, z);
    }

    private static float SquaredOval(float coordinate, float exponent) =>
        Mathf.Sign(coordinate) * Mathf.Pow(Mathf.Abs(coordinate), exponent);

    private static float DorsalKnuckles(float z) =>
        1.88f * Bell(z - 4.10f, 1.55f) + 0.72f * Bell(z - 7.12f, 0.62f) +
        0.64f * Bell(z - 9.18f, 0.62f) + 0.46f * Bell(z - 11.02f, 0.56f) +
        0.28f * Bell(z - 13.19f, 0.52f);

    private static float Bell(float distance, float width)
    {
        float d = distance / width;
        return Mathf.Exp(-d * d);
    }

    private static void AddPectoral(MeshData data, float side)
    {
        const float shoulderZ = -6.40f;
        int first = data.Count;
        foreach (FinSection section in Pectoral)
        {
            float tipMask = Mathf.SmoothStep(1.55f, 5.68f, MathF.Abs(section.X));
            AddFinRing(data, section with { X = section.X * side }, PectoralSides, shoulderZ, tipMask);
        }
        data.Tube(first, Pectoral.Length, PectoralSides,
            FinCenter(Pectoral[0], side), FinCenter(Pectoral[^1], side), reverse: side < 0f,
            shoulderZ, 0f, 1f);
    }

    private static void AddFlukes(MeshData data)
    {
        const float tailZ = 16.70f;
        int first = data.Count;
        for (int index = FlukeHalf.Length - 1; index > 0; index--)
        {
            FinSection section = FlukeHalf[index];
            float wear = index == 5 ? 0.19f : 0f;
            float tipMask = -Mathf.SmoothStep(0.30f, 6.40f, MathF.Abs(section.X));
            AddFinRing(data, section with { X = -section.X, TrailingZ = section.TrailingZ - wear }, FlukeSides, tailZ, tipMask);
        }
        foreach (FinSection section in FlukeHalf)
        {
            float tipMask = -Mathf.SmoothStep(0.30f, 6.40f, MathF.Abs(section.X));
            AddFinRing(data, section, FlukeSides, tailZ, tipMask);
        }
        data.Tube(first, 2 * FlukeHalf.Length - 1, FlukeSides,
            FinCenter(FlukeHalf[^1], -1f), FinCenter(FlukeHalf[^1], 1f), reverse: false,
            tailZ, -1f, -1f);
    }

    private static Vector3 FinCenter(FinSection section, float side) =>
        new(section.X * side, section.Y, (section.LeadingZ + section.TrailingZ) * 0.5f);

    private static void AddFinRing(MeshData data, FinSection section, int sides, float anchorZ, float finFlexMask)
    {
        Vector3 center = FinCenter(section, 1f);
        float chord = section.TrailingZ - section.LeadingZ;
        for (int index = 0; index <= sides; index++)
        {
            float angle = (index % sides) * Mathf.Tau / sides;
            float up = Mathf.Sin(angle);
            float along = Mathf.Cos(angle);
            Vector3 point = center + new Vector3(0f,
                section.Thickness * (up * (0.84f + 0.16f * along) + 0.20f * up * up),
                -0.5f * chord * along);
            data.Vertex(point, (float)index / sides, Pigment(point, up), anchorZ, finFlexMask);
        }
    }

    private static Color Pigment(Vector3 point, float vertical)
    {
        float mottling = 0.5f + 0.5f * Mathf.Sin(point.Z * 0.88f + point.X * 1.27f) *
            Mathf.Sin(point.Z * 1.64f - point.Y * 1.91f);
        Color side = Flank.Lerp(new Color(0.21f, 0.185f, 0.16f), mottling * 0.38f);
        Color color = side.Lerp(Dorsum, Mathf.SmoothStep(-0.09f, 0.82f, vertical));
        color = color.Lerp(Ventrum, Mathf.SmoothStep(0.25f, 0.98f, -vertical));
        color.A = Mathf.Lerp(0.12f, 0.78f, mottling) * (1f - Mathf.SmoothStep(0.4f, 0.9f, vertical));
        return color;
    }

    private sealed class MeshData
    {
        private readonly List<Vector3> _positions = new(1400);
        private readonly List<Vector2> _uvs = new(1400);
        private readonly List<Vector2> _uv2s = new(1400);
        private readonly List<Color> _colors = new(1400);
        private readonly List<int> _indices = new(8200);
        private readonly List<(int Start, int End)> _seams = new(72);

        internal int Count => _positions.Count;

        internal void Vertex(Vector3 point, float angular, Color color, float? anchorZ = null, float finFlexMask = 0f)
        {
            float spineZ = anchorZ ?? point.Z;
            _positions.Add(point);
            _uvs.Add(new(Mathf.Clamp((spineZ + HalfLength) / LengthMeters, 0f, 1f), angular));
            _uv2s.Add(new(finFlexMask, point.Z - spineZ));
            _colors.Add(color);
        }

        internal void Tube(int first, int rings, int sides, Vector3 front, Vector3 rear, bool reverse,
            float? anchorZ = null, float frontMask = 0f, float rearMask = 0f)
        {
            int stride = sides + 1;
            for (int ring = 0; ring < rings; ring++) _seams.Add((first + ring * stride, first + ring * stride + sides));
            for (int ring = 0; ring < rings - 1; ring++)
            for (int side = 0; side < sides; side++)
            {
                int a = first + ring * stride + side;
                Triangle(a, a + stride, a + stride + 1, reverse);
                Triangle(a, a + stride + 1, a + 1, reverse);
            }
            Cap(first, sides, front, reverse, anchorZ, frontMask);
            Cap(first + (rings - 1) * stride, sides, rear, !reverse, anchorZ, rearMask);
        }

        private void Cap(int first, int sides, Vector3 point, bool reverse, float? anchorZ, float finFlexMask)
        {
            int center = Count;
            Vertex(point, 0.5f, Pigment(point, 0f), anchorZ, finFlexMask);
            for (int side = 0; side < sides; side++) Triangle(center, first + side, first + side + 1, reverse);
        }

        private void Triangle(int a, int b, int c, bool reverse)
        {
            _indices.Add(a);
            _indices.Add(reverse ? c : b);
            _indices.Add(reverse ? b : c);
        }

        private Vector3[] SmoothNormals()
        {
            var normals = new Vector3[Count];
            for (int i = 0; i < _indices.Count; i += 3)
            {
                int a = _indices[i], b = _indices[i + 1], c = _indices[i + 2];
                Vector3 face = (_positions[c] - _positions[a]).Cross(_positions[b] - _positions[a]);
                normals[a] += face;
                normals[b] += face;
                normals[c] += face;
            }
            foreach (var (start, end) in _seams) normals[start] = normals[end] = normals[start] + normals[end];
            for (int i = 0; i < normals.Length; i++) normals[i] = normals[i].Normalized();
            return normals;
        }

        internal ArrayMesh Finish()
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _positions.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = SmoothNormals();
            arrays[(int)Mesh.ArrayType.TexUV] = _uvs.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV2] = _uv2s.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
