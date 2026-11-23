using Godot;
using System;
using System.Collections.Generic;

internal static class SteelJoints
{
    private const float PlateUp = 0.997f, ProbeClearance = 0.004f, BeadPitch = 0.017f;
    private const float MinPlateArea = 0.028f, MaxPlateArea = 2.6f, EdgeClustersPerMetre = 1.75f;
    private static readonly Color Weld = new("#71665b");

    public static void Build(List<DetailFace> steel, List<DetailFace> coating, DetailOutput output, Random random)
    {
        WeatherEdges(coating, output, random);
        var fasteners = new HashSet<Vector3I>();
        foreach (var plate in steel)
        {
            if (plate.Normal.Y < PlateUp || plate.Area < MinPlateArea || plate.Area > MaxPlateArea) continue;
            if (WeldMembers(plate, steel, output)) Fasten(plate, fasteners, output);
        }
    }

    private static void WeatherEdges(List<DetailFace> coating, DetailOutput output, Random random)
    {
        var edges = new Dictionary<(Vector3I, Vector3I), (Vector3 Normal, bool Crease)>();
        foreach (var face in coating)
        {
            Index(face.A, face.B, face.Normal); Index(face.B, face.C, face.Normal); Index(face.C, face.A, face.Normal);
        }
        foreach (var face in coating)
        {
            if (edges[EdgeKey(face.A, face.B)].Crease) Peel(face.A, face.B, face.C, face.Normal, output, random);
            if (edges[EdgeKey(face.B, face.C)].Crease) Peel(face.B, face.C, face.A, face.Normal, output, random);
            if (edges[EdgeKey(face.C, face.A)].Crease) Peel(face.C, face.A, face.B, face.Normal, output, random);
        }
        void Index(Vector3 a, Vector3 b, Vector3 n)
        {
            var key = EdgeKey(a, b);
            edges[key] = edges.TryGetValue(key, out var first) ? (first.Normal, n.Dot(first.Normal) < 0.92f) : (n, true);
        }
    }

    private static (Vector3I, Vector3I) EdgeKey(Vector3 a, Vector3 b)
    {
        const float millimetres = 1000;
        var p = (Vector3I)(a * millimetres).Round(); var q = (Vector3I)(b * millimetres).Round();
        return p < q ? (p, q) : (q, p);
    }

    private static void Peel(Vector3 a, Vector3 b, Vector3 inside, Vector3 normal, DetailOutput output, Random random)
    {
        int patches = Mathf.FloorToInt(a.DistanceTo(b) * EdgeClustersPerMetre + random.NextSingle());
        for (int patch = 0; patch < patches; patch++)
        {
            float along = random.NextSingle();
            int count = random.Next(2, 7);
            for (int i = 0; i < count; i++)
            {
                float t = Mathf.Clamp(along + (random.NextSingle() - 0.5f) * 0.19f, 0.04f, 0.96f);
                float radius = 0.010f + 0.022f * random.NextSingle();
                var seat = a.Lerp(b, t).MoveToward(inside, radius * (0.8f + random.NextSingle()));
                output.Place(Sculpture.PaintFlake, seat + normal * 0.0013f, normal,
                    new(radius, radius, radius * 1.32f), random.NextSingle() * Mathf.Tau);
            }
        }
    }

    private static bool WeldMembers(DetailFace plate, List<DetailFace> members, DetailOutput output)
    {
        bool joined = false;
        foreach (var member in members)
        {
            if (Mathf.Abs(member.Normal.Y) > 0.8f) continue;
            if (!member.Section(Vector3.Up, plate.Centre.Y + ProbeClearance, out var a, out var b)) continue;
            if (!Clip(plate, ref a, ref b) || a.DistanceSquaredTo(b) < 0.0001f) continue;
            Beads(a, b, member.Normal, output);
            joined = true;
        }
        return joined;
    }

    private static bool Clip(DetailFace face, ref Vector3 a, ref Vector3 b)
    {
        var direction = b - a;
        float enter = 0, exit = 1;
        bool valid = Inside(face.A, face.B, face.C, a, direction, ref enter, ref exit)
            && Inside(face.B, face.C, face.A, a, direction, ref enter, ref exit)
            && Inside(face.C, face.A, face.B, a, direction, ref enter, ref exit);
        b = a + direction * exit;
        a += direction * enter;
        return valid;
    }

    private static bool Inside(Vector3 p, Vector3 q, Vector3 opposite, Vector3 a, Vector3 dir, ref float enter, ref float exit)
    {
        var inward = (q - p).Cross(Vector3.Up);
        if (inward.Dot(opposite - p) < 0) inward = -inward;
        float baseDistance = inward.Dot(a - p), rate = inward.Dot(dir);
        if (Mathf.Abs(rate) < 0.000001f) return baseDistance >= 0;
        float crossing = -baseDistance / rate;
        if (rate > 0) enter = Mathf.Max(enter, crossing); else exit = Mathf.Min(exit, crossing);
        return enter < exit;
    }

    private static void Beads(Vector3 a, Vector3 b, Vector3 face, DetailOutput output)
    {
        int count = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / BeadPitch));
        for (int i = 0; i < count; i++)
        {
            var start = a.Lerp(b, (float)i / count) + face * 0.004f;
            var end = a.Lerp(b, (float)(i + 1) / count) + face * 0.004f;
            var crown = start.Lerp(end, 0.36f) + (Vector3.Up + face) * 0.0028f;
            output.Wire(start, crown, 0.009f, Weld);
            output.Wire(crown, end, 0.0075f, Weld.Darkened(0.08f));
        }
    }

    private static void Fasten(DetailFace face, HashSet<Vector3I> used, DetailOutput output)
    {
        foreach (var corner in new[] { face.A, face.B, face.C })
        {
            var key = (Vector3I)(corner * 100).Round();
            if (!used.Add(key)) continue;
            var seat = corner.MoveToward(face.Centre, 0.078f);
            output.Place(Sculpture.Rivet, seat, face.Normal, Vector3.One * 0.031f);
        }
    }
}
