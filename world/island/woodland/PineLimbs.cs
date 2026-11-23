using Godot;
using System;
using System.Collections.Generic;

public partial class PineLimbs : RefCounted
{
    public static readonly Color Bark = new Color(0.19f, 0.139f, 0.091f);
    public static readonly Color Silver = new Color(0.38f, 0.337f, 0.255f);
    private static readonly Color EndGrain = new Color(0.36f, 0.265f, 0.168f);

    public static void Grow(MeshBuilder mesh, IReadOnlyList<Vector3> path, IReadOnlyList<float> radii, int sides, bool closeBase = false)
    {
        if (!(path.Count == radii.Count && path.Count >= 2))
            throw new ArgumentException("A limb needs at least two points and one radius per point.", nameof(path));
        var rings = new List<Vector3[]>(path.Count);
        for (int i = 0; i < path.Count; i++)
        {
            var axis = (path[Mathf.Min(path.Count - 1, i + 1)] - path[Mathf.Max(0, i - 1)]).Normalized();
            rings.Add(Ring(path[i], radii[i], axis, sides));
        }
        JoinBark(mesh, rings, sides, path[0].X);
        Cap(mesh, path[^1], rings[^1], false);
        if (closeBase) Cap(mesh, path[0], rings[0], true);
    }

    private static void JoinBark(MeshBuilder mesh, List<Vector3[]> rings, int sides, float grainOffset)
    {
        for (int i = 1; i < rings.Count; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                var k = (j + 1) % sides;
                var patina = 0.25f + 0.17f * Mathf.Sin(j * 2.89f + grainOffset);
                var color = Bark.Lerp(Silver, patina);
                mesh.Quad(rings[i - 1][j], rings[i - 1][k], rings[i][k], rings[i][j], color);
            }
        }
    }

    private static void Cap(MeshBuilder mesh, Vector3 centre, Vector3[] rim, bool baseEnd)
    {
        for (int i = 0; i < rim.Length; i++)
        {
            var a = rim[i];
            var b = rim[(i + 1) % rim.Length];
            mesh.Triangle(centre, baseEnd ? b : a, baseEnd ? a : b, EndGrain);
        }
    }

    private static Vector3[] Ring(Vector3 centre, float radius, Vector3 axis, int sides)
    {
        var across = (Vector3.Forward - axis * axis.Dot(Vector3.Forward)).Normalized();
        if (across.LengthSquared() < 0.001f)
        {
            across = Vector3.Right;
        }
        var other = axis.Cross(across);
        var points = new List<Vector3>();
        for (int j = 0; j < sides; j++)
        {
            var a = Mathf.Tau * j / (float)sides;
            var fluting = 1.0f + 0.09f * Mathf.Cos(3.0f * a + centre.Y * 0.37f) + 0.046f * Mathf.Sin(5.0f * a);
            points.Add(centre + (across * Mathf.Cos(a) + other * Mathf.Sin(a)) * radius * fluting);
        }
        return points.ToArray();
    }
}
