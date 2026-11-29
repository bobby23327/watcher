using Godot;
using System;

internal static class SeaAnimalMesh
{
    private const int Sides = 12;
    private static readonly Color WhaleBack = new(0.18f, 0.24f, 0.27f);
    private static readonly Color WhaleBelly = new(0.42f, 0.46f, 0.44f);
    private static readonly Color[] Coats = [new(0.52f, 0.49f, 0.40f), new(0.36f, 0.36f, 0.35f), new(0.55f, 0.43f, 0.34f)];

    private readonly record struct Section(float Z, float Y, float Width, float Height)
    {
        internal Vector3 Point(int side)
        {
            float angle = side * Mathf.Tau / Sides;
            return new(Width * Mathf.Cos(angle), Y + Height * Mathf.Sin(angle), Z);
        }
    }

    internal static Mesh Whale(Material pigment)
    {
        Section[] trunk =
        [
            new(-5.75f, -0.22f, 0.12f, 0.14f), new(-5.22f, -0.14f, 0.75f, 0.45f),
            new(-4.25f, 0f, 1.08f, 0.68f), new(-2.58f, 0.11f, 1.32f, 0.96f),
            new(-0.42f, 0.12f, 1.20f, 0.97f), new(1.38f, -0.03f, 0.78f, 0.66f),
            new(3.12f, -0.20f, 0.45f, 0.39f), new(4.98f, -0.28f, 0.20f, 0.15f),
            new(5.51f, -0.25f, 0.14f, 0.10f)
        ];
        var faces = new SeaMeshFaces();
        Skin(faces, trunk, WhaleBack, WhaleBelly, seed: 7201);
        Dorsal(faces);
        for (int side = -1; side <= 1; side += 2)
        {
            faces.Fin(new(side * 0.12f, -0.25f, 4.84f), new(side * 2.55f, -0.09f, 6.21f),
                new(side * 0.28f, -0.28f, 5.99f), 0.15f, WhaleBack);
            faces.Fin(new(side * 1.02f, -0.55f, -2.65f), new(side * 2.49f, -1.01f, 0.76f),
                new(side * 0.88f, -0.59f, -1.08f), 0.11f, WhaleBelly.Darkened(0.30f));
        }
        return faces.Finish(pigment);
    }

    private static void Dorsal(SeaMeshFaces faces)
    {
        var leading = new Vector3(0f, 1.03f, 0.18f);
        var tip = new Vector3(0f, 1.42f, 1.06f);
        var trailing = new Vector3(0f, 0.62f, 1.72f);
        const float FinWidth = 0.19f;
        for (int side = -1; side <= 1; side += 2)
        {
            var root = new Vector3(side * FinWidth, 0.87f, 0.78f);
            faces.Triangle(leading, tip, root, Vector3.Right * side, WhaleBack);
            faces.Triangle(tip, trailing, root, Vector3.Right * side, WhaleBack.Darkened(0.06f));
        }
    }

    internal static (Mesh Body, Mesh Head) Seal(int coat, Material pigment)
    {
        Color back = Coats[coat];
        Color belly = back.Lightened(0.22f);
        var body = new SeaMeshFaces();
        Section[] trunk =
        [
            new(-0.69f, 0.27f, 0.092f, 0.087f), new(-0.48f, 0.25f, 0.17f, 0.18f),
            new(-0.20f, 0.25f, 0.255f, 0.23f), new(0.17f, 0.23f, 0.27f, 0.21f),
            new(0.52f, 0.15f, 0.17f, 0.12f), new(0.76f, 0.087f, 0.096f, 0.067f)
        ];
        Skin(body, trunk, back, belly, seed: 2309 + coat);
        for (int side = -1; side <= 1; side += 2)
        {
            body.Fin(new(side * 0.15f, 0.095f, -0.36f), new(side * 0.34f, 0.04f, 0.17f),
                new(side * 0.08f, 0.041f, -0.07f), 0.051f, back.Darkened(0.24f));
            body.Fin(new(side * 0.046f, 0.075f, 0.62f), new(side * 0.20f, 0.036f, 1.06f),
                new(side * 0.031f, 0.045f, 1.00f), 0.049f, back.Darkened(0.20f));
        }
        return (body.Finish(pigment), SealHead(back, belly, pigment));
    }

    private static Mesh SealHead(Color back, Color belly, Material pigment)
    {
        var head = new SeaMeshFaces();
        Section[] profile =
        [
            new(-0.388f, -0.01f, 0.067f, 0.053f), new(-0.31f, 0.015f, 0.13f, 0.098f),
            new(-0.21f, 0.045f, 0.161f, 0.149f), new(-0.06f, 0.036f, 0.144f, 0.14f),
            new(0.051f, -0.015f, 0.101f, 0.097f)
        ];
        Skin(head, profile, back, belly, seed: 3409);
        Color eye = new(0.025f, 0.035f, 0.038f);
        for (int side = -1; side <= 1; side += 2)
        {
            var center = new Vector3(side * 0.152f, 0.114f, -0.23f);
            head.Quad(center + new Vector3(0f, 0.019f, 0.008f), center + new Vector3(side * 0.004f, 0.002f, -0.022f),
                center + new Vector3(side * 0.004f, -0.015f, -0.006f), center + new Vector3(0f, -0.003f, 0.016f),
                Vector3.Right * side, eye);
        }
        head.Triangle(new(-0.039f, 0.023f, -0.389f), new(0.04f, 0.02f, -0.389f),
            new(0f, -0.024f, -0.392f), Vector3.Forward, eye);
        return head.Finish(pigment);
    }

    private static void Skin(SeaMeshFaces faces, Section[] sections, Color back, Color belly, int seed)
    {
        var random = new Random(seed);
        for (int index = 1; index < sections.Length; index++)
        {
            Section front = sections[index - 1], rear = sections[index];
            for (int side = 0; side < Sides; side++)
            {
                Vector3 a = front.Point(side), b = front.Point(side + 1);
                Vector3 c = rear.Point(side + 1), d = rear.Point(side);
                Vector3 outward = (a + b + c + d) * 0.25f - new Vector3(0, (front.Y + rear.Y) * 0.5f, (front.Z + rear.Z) * 0.5f);
                float light = Mathf.SmoothStep(0.30f, 0.94f, -outward.Normalized().Y);
                Color color = back.Lerp(belly, light).Darkened(random.NextSingle() * 0.21f);
                if (random.NextSingle() < 0.14f) color = color.Lightened(0.085f);
                faces.Quad(a, b, c, d, outward, color);
            }
        }
        End(faces, sections[0], Vector3.Forward, back);
        End(faces, sections[^1], Vector3.Back, back);
    }

    private static void End(SeaMeshFaces faces, Section section, Vector3 outside, Color pigment)
    {
        var center = new Vector3(0f, section.Y, section.Z) + outside * 0.018f;
        for (int edge = 0; edge < Sides; edge++)
            faces.Triangle(center, section.Point(edge), section.Point(edge + 1), outside, pigment);
    }
}
