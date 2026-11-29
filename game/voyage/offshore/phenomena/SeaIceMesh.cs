using Godot;
using System;

internal static class SeaIceMesh
{
    private const int Sides = 10;
    private const int Rings = 4;
    private static readonly float[] RimWidths = [0.86f, 1f, 0.94f, 0.63f];
    private static readonly Color[] Strata =
    [
        new(0.32f, 0.55f, 0.61f),
        new(0.49f, 0.72f, 0.77f),
        new(0.66f, 0.81f, 0.85f),
        new(0.81f, 0.89f, 0.91f)
    ];

    internal static IceModel Build(IceForm form, Material pigment)
    {
        var seed = new Random(14121 + (int)form * 3329);
        var ring = Rim(form, seed);
        var faces = new SeaMeshFaces();
        for (int layer = 0; layer < Rings - 1; layer++)
        {
            int lower = layer * Sides, upper = lower + Sides;
            for (int side = 0; side < Sides; side++)
            {
                int next = (side + 1) % Sides;
                Vector3 outward = (ring[lower + side] + ring[lower + next]) * new Vector3(1, 0, 1);
                Color color = Vary(Strata[layer], seed);
                faces.Quad(ring[lower + side], ring[lower + next], ring[upper + next], ring[upper + side], outward, color);
            }
        }
        Cap(faces, ring, seed, form);
        return new(faces.Finish(pigment), ring);
    }

    private static Vector3[] Rim(IceForm form, Random random)
    {
        float ridge = form == IceForm.Ridge ? 1f : 0f;
        float roundness = form == IceForm.Pan ? 0.91f : 0.68f;
        var points = new Vector3[Rings * Sides];
        for (int side = 0; side < Sides; side++)
        {
            float angle = (side + SeaPhenomenon.Range(random, -0.31f, 0.31f)) * Mathf.Tau / Sides;
            float rough = SeaPhenomenon.Range(random, roundness, 1.12f) * 0.5f;
            Vector2 edge = Vector2.FromAngle(angle) * rough;
            float lip = SeaPhenomenon.Range(random, -0.10f, 0.10f);
            points[side] = RimPoint(edge, 0, -0.48f, 0f);
            points[Sides + side] = RimPoint(edge, 1, -0.08f + lip * 0.15f, 0f);
            points[2 * Sides + side] = RimPoint(edge, 2, 0.27f + lip, 0f);
            points[3 * Sides + side] = RimPoint(edge, 3, 0.34f + lip + ridge * Mathf.Max(0f, edge.X), ridge * 0.12f);
        }
        return points;
    }

    private static Vector3 RimPoint(Vector2 edge, int rim, float height, float shift) =>
        new(edge.X * RimWidths[rim] + shift, height, edge.Y * RimWidths[rim] - shift * 0.5f);

    private static void Cap(SeaMeshFaces faces, Vector3[] ring, Random random, IceForm form)
    {
        int top = (Rings - 1) * Sides;
        var peak = form == IceForm.Ridge ? new Vector3(0.19f, 0.68f, -0.12f) : new Vector3(-0.04f, 0.39f, 0.05f);
        for (int side = 0; side < Sides; side++)
        {
            int next = (side + 1) % Sides;
            faces.Triangle(peak, ring[top + side], ring[top + next], Vector3.Up, Vary(Strata[3], random));
            faces.Triangle(Vector3.Down * 0.48f, ring[side], ring[next], Vector3.Down, Strata[0]);
        }
    }

    private static Color Vary(Color pigment, Random random) =>
        pigment.Lerp(Colors.White, 0.08f * random.NextSingle()).Darkened(0.14f * random.NextSingle());
}
