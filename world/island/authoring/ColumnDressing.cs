using Godot;
using System;
using CrustVertex = MeshBuilder.ShadedVertex;

public partial class ColumnDressing : RefCounted
{
    private const float CrustBedClearance = 0.004f;
    public static readonly Color Fescue = new Color(0.32f, 0.225f, 0.093f);
    public static readonly Color Straw = new Color(0.53f, 0.405f, 0.19f);
    public static readonly Color Lichen = new Color(0.13f, 0.16f, 0.057f);
    public static readonly Color Salt = new Color(0.49f, 0.51f, 0.43f);
    public MeshBuilder Flora = new MeshBuilder(MeshBuilder.VertexData.TexturedFoliage);

    public void Scatter(Vector3 peak, Vector3[] rim, float humidity, RandomNumberGenerator random)
    {
        var edge = random.RandiRange(0, rim.Length - 1);
        var anchor = rim[edge].Lerp(rim[(edge + 1) % rim.Length], random.RandfRange(0.18f, 0.82f));
        var middle = new Vector3(peak.X, anchor.Y + 0.055f, peak.Z);
        if (humidity > 0.05f && random.Randf() < 0.54f)
        {
            Vector3[] cap = [peak, ..rim, rim[0]];
            LichenPatch(anchor.Lerp(middle, 0.35f), cap, random);
        }
        if (humidity > -0.12f && random.Randf() < 0.23f)
        {
            Tussock(anchor.Lerp(middle, 0.33f), random);
        }
        if (random.Randf() < 0.071f)
        {
            SaltSpines(anchor.Lerp(middle, 0.27f), random);
        }
    }

    public void Tussock(Vector3 root, RandomNumberGenerator random)
    {
        var scale = random.RandfRange(0.58f, 1.35f);
        var bladeCount = random.RandiRange(16, 32);
        for (int blade = 0; blade < bladeCount; blade++)
        {
            var angle = random.Randf() * Mathf.Tau;
            var tip = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var offset = tip * random.RandfRange(0.0f, 0.13f) * scale;
            var @base = root + offset;
            var wind = (new Vector3(0.85f, 0, -0.26f) + tip * 0.85f) * random.RandfRange(0.12f, 0.38f);
            var bend = @base + (wind * 0.25f + Vector3.Up * random.RandfRange(0.23f, 0.47f)) * scale;
            var end = bend + (wind + Vector3.Down * random.RandfRange(-0.08f, 0.16f)) * scale;
            var width = random.RandfRange(0.009f, 0.022f) * scale;
            var color = Fescue.Lerp(Straw, random.Randf() * 0.85f);
            new GrassBlade(@base, bend, end, width, color.Darkened(0.25f), color, 1).Append(Flora, 4);
        }
    }

    private void LichenPatch(Vector3 root, Vector3[] cap, RandomNumberGenerator random)
    {
        var clumpCount = random.RandiRange(4, 9);
        for (int clump = 0; clump < clumpCount; clump++)
        {
            var heading = Vector2.FromAngle(random.Randf() * Mathf.Tau);
            var offset = heading * random.RandfRange(0.04f, 0.28f);
            var centre = root + new Vector3(offset.X, 0, offset.Y);
            var radius = random.RandfRange(0.065f, 0.21f);
            var tint = Lichen * random.RandfRange(0.48f, 1.18f);
            if (!TurfMesh.TrySurfaceHeight(cap, centre, out _)) continue;
            var p = SiteLayout.Horizontal(centre);
            for (int i = 1; i < cap.Length - 1; i++)
                radius = Mathf.Min(radius, 0.86f * p.DistanceTo(Geometry2D.GetClosestPointToSegment(p,
                    SiteLayout.Horizontal(cap[i]), SiteLayout.Horizontal(cap[i + 1]))));
            if (radius > 0.025f) LichenLobe(centre, cap, radius, heading.Angle(), tint);
        }
    }

    private void LichenLobe(Vector3 centre, Vector3[] cap, float radius, float phase, Color tint)
    {
        const int sides = 10;
        var apex = CrustPoint(centre, cap, radius, phase, 0, 0, tint);
        var mid = new CrustVertex[sides];
        var lip = new CrustVertex[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = phase + i * Mathf.Tau / sides;
            mid[i] = CrustPoint(centre, cap, radius, phase, angle, 0.71f, tint);
            lip[i] = CrustPoint(centre, cap, radius, phase, angle, 1.0f, tint);
        }
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            Flora.Triangle(apex, mid[next], mid[i]);
            Flora.Triangle(mid[i], mid[next], lip[i]);
            Flora.Triangle(lip[i], mid[next], lip[next]);
        }
    }

    private static CrustVertex CrustPoint(Vector3 centre, Vector3[] cap, float radius, float phase,
        float angle, float t, Color tint)
    {
        var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        float w = 0.95f + 0.08f * Mathf.Cos(3 * angle + phase) + 0.05f * Mathf.Sin(2 * angle - phase);
        var p = centre + radial * (radius * t * w);
        if (!TurfMesh.TrySurfaceHeight(cap, p, out float bed))
            throw new InvalidOperationException($"Lichen exceeds its supporting basalt cap at {p}.");
        p.Y = bed + CrustBedClearance + Mathf.Min(0.014f, radius * 0.12f) * (1 - t * t);
        return new CrustVertex(p, (Vector3.Up + radial * (0.22f * t)).Normalized(), tint, 0, new Vector2(2 + t, 0));
    }

    public void SaltSpines(Vector3 root, RandomNumberGenerator random)
    {
        var shardCount = random.RandiRange(3, 7);
        for (int shard = 0; shard < shardCount; shard++)
        {
            var offset = new Vector3(random.RandfRange(-0.13f, 0.13f), 0.025f, random.RandfRange(-0.14f, 0.14f));
            var height = random.RandfRange(0.027f, 0.081f);
            Flora.Tube(root + offset, root + offset + Vector3.Up * height, height * 0.38f, Salt, 4);
        }
    }
}
