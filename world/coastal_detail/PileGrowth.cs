using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class PileGrowth
{
    private const float SwashTop = 1.14f, SwashBottom = -0.95f, ColoniesPerSquareMetre = 14;
    private const float BindingAboveDatum = 0.91f, StrandRadius = 0.0042f, CoilPitch = 0.022f;
    private const int CoilTurns = 3;
    private static readonly Color Rust = new("#794832"), ExposedIron = new("#66584c");

    public static void Build(List<DetailFace> timber, DetailOutput output, Random random, float datum)
    {
        var sides = timber.Where(f => Mathf.Abs(f.Normal.Y) < 0.65f && f.Area > 0.00001f).ToList();
        foreach (var face in sides)
        {
            int clusters = Mathf.FloorToInt(face.Area * ColoniesPerSquareMetre + random.NextSingle());
            for (int i = 0; i < clusters; i++) Colony(face, sides, output, random, datum);
        }
        Bindings(sides, output, datum + BindingAboveDatum);
    }

    private static void Colony(DetailFace face, List<DetailFace> sides, DetailOutput output, Random random, float datum)
    {
        var centre = face.Sample(random);
        float elevation = centre.Y - datum;
        if (elevation < SwashBottom || elevation > SwashTop) return;
        var n = face.Normal;
        var tangent = Vector3.Up.Cross(n).Normalized();
        int shells = random.Next(7, 17);
        for (int i = 0; i < shells; i++)
        {
            var disc = Vector2.FromAngle(random.NextSingle() * Mathf.Tau) * Mathf.Sqrt(random.NextSingle());
            var target = centre + tangent * disc.X * 0.115f + Vector3.Up * disc.Y * 0.081f;
            if (!Project(sides, target, n, out var seat, out var normal)) continue;
            float radius = Mathf.Lerp(0.013f, 0.039f, random.NextSingle());
            output.Place(Sculpture.Barnacle, seat, normal, new(radius, radius * (0.7f + random.NextSingle() * 0.3f), radius), random.NextSingle() * Mathf.Tau);
        }
        if (elevation > 0.48f || random.NextSingle() > 0.29f) return;
        int fronds = random.Next(2, 5);
        for (int i = 0; i < fronds; i++)
        {
            float length = Mathf.Lerp(0.38f, 0.96f, random.NextSingle());
            output.Place(Sculpture.Kelp, centre + n * 0.008f, n, new(length * 0.68f, length, length),
                Mathf.Lerp(-0.45f, 0.45f, random.NextSingle()));
        }
    }

    private static bool Project(List<DetailFace> faces, Vector3 target, Vector3 outward, out Vector3 seat, out Vector3 normal)
    {
        float nearest = float.PositiveInfinity;
        seat = default; normal = default;
        foreach (var f in faces)
        {
            if (outward.Dot(f.Normal) < 0.28f || !f.Section(Vector3.Up, target.Y, out var a, out var b)) continue;
            var segment = b - a;
            float t = Mathf.Clamp((target - a).Dot(segment) / segment.LengthSquared(), 0, 1);
            var p = a + segment * t;
            float d = target.DistanceSquaredTo(p);
            if (d >= nearest) continue;
            nearest = d; seat = p; normal = f.Normal;
        }
        return nearest < 0.07f * 0.07f;
    }

    private static void Bindings(List<DetailFace> sides, DetailOutput output, float height)
    {
        var segments = new List<(Vector3 A, Vector3 B)>();
        foreach (var face in sides)
            if (face.Section(Vector3.Up, height, out var a, out var b)) segments.Add((a, b));
        const float joinTolerance = 0.002f;
        while (segments.Count > 0)
        {
            var edge = segments[^1]; segments.RemoveAt(segments.Count - 1);
            var loop = new List<Vector3> { edge.A, edge.B };
            while (loop[^1].DistanceTo(loop[0]) > joinTolerance)
            {
                int next = segments.FindIndex(e => Mathf.Min(e.A.DistanceTo(loop[^1]), e.B.DistanceTo(loop[^1])) <= joinTolerance);
                if (next < 0) break;
                edge = segments[next]; segments.RemoveAt(next);
                loop.Add(edge.A.DistanceTo(loop[^1]) <= joinTolerance ? edge.B : edge.A);
            }
            if (loop.Count >= 4 && loop[0].DistanceTo(loop[^1]) <= joinTolerance) Coil(sides, loop, output);
        }
    }

    private static void Coil(List<DetailFace> sides, List<Vector3> loop, DetailOutput output)
    {
        var centre = Vector3.Zero;
        float perimeter = 0;
        for (int i = 1; i < loop.Count; i++)
        {
            float span = loop[i].DistanceTo(loop[i - 1]);
            centre += loop[i].Lerp(loop[i - 1], 0.5f) * span;
            perimeter += span;
        }
        if (perimeter < 0.33f) return;
        centre /= perimeter;
        float phase = 0;
        Vector3? previousA = null, previousB = null;
        for (int turn = 0; turn < CoilTurns; turn++)
            for (int i = 1; i < loop.Count; i++)
            {
                var start = loop[i - 1]; var end = loop[i];
                float span = start.DistanceTo(end);
                int cuts = Mathf.Max(1, Mathf.CeilToInt(span / 0.013f));
                for (int j = 0; j < cuts; j++)
                    Twist(sides, start.Lerp(end, (float)j / cuts), centre, phase + span * j / cuts, perimeter, output, ref previousA, ref previousB);
                phase += span;
            }
    }

    private static void Twist(List<DetailFace> sides, Vector3 p, Vector3 centre, float travel, float perimeter, DetailOutput output,
        ref Vector3? previousA, ref Vector3? previousB)
    {
        var radial = (p - centre).Normalized();
        var guide = p + Vector3.Up * (travel / perimeter * CoilPitch);
        if (!Project(sides, guide, radial, out var seat, out var normal)) { previousA = null; previousB = null; return; }
        var helix = seat + normal * StrandRadius * 1.7f;
        float twist = travel * Mathf.Tau / 0.063f;
        var offset = (normal * Mathf.Cos(twist) + Vector3.Up * Mathf.Sin(twist)) * StrandRadius * 0.71f;
        if (previousA is Vector3 a && previousB is Vector3 b)
        {
            output.Wire(a, helix + offset, StrandRadius, Rust);
            output.Wire(b, helix - offset, StrandRadius, ExposedIron);
        }
        previousA = helix + offset; previousB = helix - offset;
    }
}
