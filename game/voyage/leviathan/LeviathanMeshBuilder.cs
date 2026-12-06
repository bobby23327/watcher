using Godot;
using System.Collections.Generic;

internal static class LeviathanMeshBuilder
{
    internal const float LengthMeters = 38f;
    internal const float HalfLength = LengthMeters * 0.5f;
    private const int BodySides = 24;
    private const int PectoralSides = 8;
    private const int FlukeSides = 10;
    private const float ArchScale = 0.40f;
    private const float LateralScale = 0.42f;
    private const float TailLiftScale = 0.32f;
    private const float TailSwayScale = 0.12f;
    private const float TailStart = 0.10f;
    private const float TailWave = 3.2f;
    private static readonly Color Dorsum = new(0.075f, 0.095f, 0.110f);
    private static readonly Color Flank = new(0.145f, 0.157f, 0.155f);
    private static readonly Color Ventrum = new(0.24f, 0.27f, 0.28f);

    private readonly record struct BodySection(float Z, float CenterY, float Width, float Crown, float Keel);
    private readonly record struct FinSection(float X, float Y, float LeadingZ, float TrailingZ, float Thickness);

    private static readonly BodySection[] Body =
    [
        new(-19.00f,  0.14f, 1.28f, 1.83f, 1.05f), new(-18.83f,  0.16f, 1.83f, 2.40f, 1.48f),
        new(-18.35f,  0.20f, 2.14f, 2.66f, 1.75f), new(-17.65f,  0.20f, 2.29f, 2.77f, 1.90f),
        new(-16.78f,  0.18f, 2.37f, 2.86f, 1.99f), new(-15.62f,  0.15f, 2.41f, 2.91f, 2.11f),
        new(-14.18f,  0.11f, 2.44f, 2.87f, 2.22f), new(-12.63f,  0.08f, 2.47f, 2.79f, 2.29f),
        new(-11.25f,  0.06f, 2.49f, 2.68f, 2.35f), new(-10.35f,  0.04f, 2.51f, 2.62f, 2.37f),
        new( -9.78f,  0.03f, 2.52f, 2.59f, 2.38f), new( -9.24f,  0.01f, 2.55f, 2.57f, 2.38f),
        new( -8.48f, -0.01f, 2.60f, 2.55f, 2.40f), new( -7.44f, -0.04f, 2.69f, 2.53f, 2.45f),
        new( -6.15f, -0.06f, 2.72f, 2.49f, 2.50f), new( -4.60f, -0.05f, 2.64f, 2.45f, 2.45f),
        new( -2.87f, -0.04f, 2.48f, 2.39f, 2.30f), new( -1.20f, -0.02f, 2.28f, 2.30f, 2.10f),
        new(  0.60f,  0.01f, 2.03f, 2.14f, 1.82f), new(  2.16f,  0.04f, 1.77f, 1.96f, 1.58f),
        new(  3.56f,  0.09f, 1.56f, 1.77f, 1.40f), new(  4.59f,  0.10f, 1.39f, 1.60f, 1.25f),
        new(  5.35f,  0.09f, 1.29f, 1.51f, 1.13f), new(  6.35f,  0.08f, 1.18f, 1.38f, 1.01f),
        new(  7.12f,  0.05f, 1.10f, 1.29f, 0.93f), new(  8.15f,  0.01f, 0.98f, 1.17f, 0.84f),
        new(  9.18f, -0.05f, 0.88f, 1.03f, 0.77f), new( 10.08f, -0.10f, 0.81f, 0.91f, 0.69f),
        new( 11.02f, -0.15f, 0.74f, 0.81f, 0.62f), new( 12.04f, -0.21f, 0.70f, 0.71f, 0.55f),
        new( 13.19f, -0.26f, 0.66f, 0.61f, 0.48f), new( 14.47f, -0.31f, 0.63f, 0.51f, 0.41f),
        new( 15.51f, -0.34f, 0.61f, 0.40f, 0.35f), new( 16.70f, -0.35f, 0.47f, 0.24f, 0.25f),
    ];

    private static readonly FinSection[] Pectoral =
    [
        new(1.37f, -1.26f, -8.80f, -4.25f, 0.40f), new(2.23f, -1.37f, -8.86f, -4.11f, 0.37f),
        new(2.83f, -1.58f, -8.36f, -4.20f, 0.31f), new(3.32f, -1.85f, -7.59f, -4.51f, 0.23f),
        new(3.64f, -2.08f, -6.69f, -4.91f, 0.13f), new(3.75f, -2.24f, -5.72f, -5.54f, 0.03f),
    ];

    private static readonly FinSection[] FlukeHalf =
    [
        new(0.00f, -0.35f, 15.06f, 17.47f, 0.36f), new(0.51f, -0.34f, 14.78f, 18.40f, 0.43f),
        new(1.24f, -0.26f, 14.23f, 19.00f, 0.44f), new(2.06f, -0.18f, 14.42f, 18.81f, 0.37f),
        new(3.03f, -0.08f, 14.93f, 18.38f, 0.29f), new(3.92f,  0.06f, 15.57f, 17.93f, 0.21f),
        new(4.61f,  0.19f, 16.48f, 17.96f, 0.14f), new(5.08f,  0.29f, 17.39f, 18.05f, 0.07f),
        new(5.25f,  0.34f, 17.92f, 18.03f, 0.02f),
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

    // The waterfall sockets use the same centerline as leviathan_skin.gdshader.
    internal static Vector3 DeformPoint(Vector3 point, Vector4 spine)
    {
        float z = point.Z / HalfLength;
        float t = Mathf.Clamp((z - TailStart) / (1f - TailStart), 0f, 1f);
        float tail = t * t * (3f - 2f * t) * spine.W;
        float phase = spine.Z - TailWave * t;
        point.X += (spine.Y * LateralScale * z * z + tail * TailSwayScale * Mathf.Sin(phase + 0.75f)) * HalfLength;
        point.Y += (-spine.X * ArchScale * z * z + tail * TailLiftScale * Mathf.Sin(phase)) * HalfLength;
        return point;
    }

    internal static Aabb DeformedBounds(Aabb restBounds, Vector4 spine)
    {
        float x = (Mathf.Abs(spine.Y) * LateralScale + Mathf.Abs(spine.W) * TailSwayScale) * HalfLength;
        float y = (Mathf.Abs(spine.X) * ArchScale + Mathf.Abs(spine.W) * TailLiftScale) * HalfLength;
        var padding = new Vector3(x, y, 0f);
        return new(restBounds.Position - padding, restBounds.Size + padding * 2f);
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
        0.93f * Bell(z - 4.59f, 1.20f) + 0.29f * Bell(z - 7.12f, 0.52f) +
        0.34f * Bell(z - 9.18f, 0.57f) + 0.25f * Bell(z - 11.02f, 0.52f) +
        0.14f * Bell(z - 13.19f, 0.51f);

    private static float Bell(float distance, float width)
    {
        float d = distance / width;
        return Mathf.Exp(-d * d);
    }

    private static void AddPectoral(MeshData data, float side)
    {
        int first = data.Count;
        foreach (FinSection section in Pectoral)
            AddFinRing(data, section with { X = section.X * side }, PectoralSides);
        data.Tube(first, Pectoral.Length, PectoralSides,
            FinCenter(Pectoral[0], side), FinCenter(Pectoral[^1], side), reverse: side < 0f);
    }

    private static void AddFlukes(MeshData data)
    {
        int first = data.Count;
        for (int index = FlukeHalf.Length - 1; index > 0; index--)
        {
            FinSection section = FlukeHalf[index];
            float wear = index == 5 ? 0.19f : 0f;
            AddFinRing(data, section with { X = -section.X, TrailingZ = section.TrailingZ - wear }, FlukeSides);
        }
        foreach (FinSection section in FlukeHalf) AddFinRing(data, section, FlukeSides);
        data.Tube(first, 2 * FlukeHalf.Length - 1, FlukeSides,
            FinCenter(FlukeHalf[^1], -1f), FinCenter(FlukeHalf[^1], 1f), reverse: false);
    }

    private static Vector3 FinCenter(FinSection section, float side) =>
        new(section.X * side, section.Y, (section.LeadingZ + section.TrailingZ) * 0.5f);

    private static void AddFinRing(MeshData data, FinSection section, int sides)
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
            data.Vertex(point, (float)index / sides, Pigment(point, up));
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
        private readonly List<Vector3> _positions = new(1200);
        private readonly List<Vector2> _uvs = new(1200);
        private readonly List<Color> _colors = new(1200);
        private readonly List<int> _indices = new(6900);
        private readonly List<(int Start, int End)> _seams = new(64);

        internal int Count => _positions.Count;

        internal void Vertex(Vector3 point, float angular, Color color)
        {
            _positions.Add(point);
            _uvs.Add(new((point.Z + HalfLength) / LengthMeters, angular));
            _colors.Add(color);
        }

        internal void Tube(int first, int rings, int sides, Vector3 front, Vector3 rear, bool reverse)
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
            Cap(first, sides, front, reverse);
            Cap(first + (rings - 1) * stride, sides, rear, !reverse);
        }

        private void Cap(int first, int sides, Vector3 point, bool reverse)
        {
            int center = Count;
            Vertex(point, 0.5f, Pigment(point, 0f));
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
            arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
