using Godot;
using System;

internal static partial class FlotsamGeometry
{
    private const int TimberFaces = 8;
    private readonly record struct LogSection(Vector3 Center, float Radius);
    private static readonly Color ScouredHeartwood = new(0.66f, 0.52f, 0.36f);
    private static readonly Color WeatheredBark = new(0.46f, 0.36f, 0.27f);

    private static ArrayMesh Timber()
    {
        var mesh = new MeshBuilder();
        LogSection[] rings = [
            new(new(-1.06f, -0.04f, -0.025f), 0.075f), new(new(-0.83f, -0.04f, -0.005f), 0.111f),
            new(new(-0.38f, 0.008f, 0.025f), 0.153f), new(new(0.22f, 0.014f, 0.023f), 0.164f),
            new(new(0.67f, -0.003f, -0.016f), 0.144f), new(new(1.03f, -0.027f, -0.061f), 0.102f),
        ];
        for (int side = 0; side < TimberFaces; side++)
            TimberFace(mesh, rings, side);
        Splinter(mesh, new(-0.49f, 0.055f, -0.052f), new(-0.73f, 0.166f, -0.24f), 0.073f);
        Splinter(mesh, new(0.27f, 0.067f, 0.064f), new(0.56f, 0.23f, 0.34f), 0.090f);
        Splinter(mesh, new(0.62f, 0.06f, -0.034f), new(0.79f, 0.145f, -0.18f), 0.061f);
        return mesh.Commit();
    }

    private static void TimberFace(MeshBuilder mesh, ReadOnlySpan<LogSection> rings, int side)
    {
        int next = (side + 1) % TimberFaces;
        for (int ring = 1; ring < rings.Length; ring++)
        {
            var tint = (ring == 1 || (side + ring) % 6 == 0) ? ScouredHeartwood : WeatheredBark;
            tint = tint.Lightened(0.015f * (side % 3));
            mesh.Quad(LogPoint(rings[ring - 1], side, ring - 1), LogPoint(rings[ring - 1], next, ring - 1),
                LogPoint(rings[ring], next, ring), LogPoint(rings[ring], side, ring), tint);
        }
        int last = rings.Length - 1;
        mesh.Triangle(rings[0].Center, LogPoint(rings[0], next, 0), LogPoint(rings[0], side, 0), ScouredHeartwood);
        mesh.Triangle(rings[last].Center, LogPoint(rings[last], side, last), LogPoint(rings[last], next, last), ScouredHeartwood);
    }

    private static Vector3 LogPoint(LogSection ring, int side, int index)
    {
        float shape = 1f + 0.13f * Mathf.Sin(side * 2.71f + index * 1.6f);
        var rim = Around(Vector3.Up, Vector3.Back, side, TimberFaces);
        return ring.Center + rim * (ring.Radius * shape) + Vector3.Right * (0.041f * Mathf.Sin(side * 1.89f + index * 4.6f));
    }

    private static void Splinter(MeshBuilder mesh, Vector3 root, Vector3 tip, float radius)
    {
        var branch = tip - root;
        float length = branch.Length();
        Profile(mesh, root, branch, [
            new(0f, radius, WeatheredBark),
            new(length * 0.62f, radius * 0.53f, WeatheredBark),
            new(length, radius * 0.27f, ScouredHeartwood),
        ], 5);
    }
}
