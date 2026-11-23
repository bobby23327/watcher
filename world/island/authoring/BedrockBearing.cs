using Godot;
using System;
using System.Collections.Generic;

public sealed class BedrockBearing
{
    private const float CellMetres = 2f;
    private readonly Dictionary<Vector2I, List<Cap>> _bins = [];
    private readonly record struct Cap(Vector3 A, Vector3 B, Vector3 C, float ProjectedArea);

    public BedrockBearing(ConcavePolygonShape3D rock)
    {
        ArgumentNullException.ThrowIfNull(rock);
        var faces = rock.Data;
        for (int i = 0; i < faces.Length; i += 3)
        {
            Vector3 a = faces[i], b = faces[i + 1], c = faces[i + 2];
            float area = SiteLayout.Horizontal(b - a).Cross(SiteLayout.Horizontal(c - a));
            if (area <= 0.000001f) continue;
            var min = Bin(a.Min(b).Min(c));
            var max = Bin(a.Max(b).Max(c));
            for (int x = min.X; x <= max.X; x++)
            for (int z = min.Y; z <= max.Y; z++)
                Add(new Vector2I(x,z), new Cap(a,b,c,area));
        }
    }

    public float Seat(Vector3 edge)
    {
        // The outer retaining course can leave the last exposed stack and bear directly on the seabed.
        float bed = Geology.Seabed;
        if (!_bins.TryGetValue(Bin(edge), out var caps)) return bed;
        foreach (var face in caps)
        {
            var local = SiteLayout.Horizontal(edge - face.A);
            float v = local.Cross(SiteLayout.Horizontal(face.C - face.A)) / face.ProjectedArea;
            float w = SiteLayout.Horizontal(face.B - face.A).Cross(local) / face.ProjectedArea;
            if (v < -0.0001f || w < -0.0001f || v + w > 1.0001f) continue;
            float height = face.A.Y + v * (face.B.Y - face.A.Y) + w * (face.C.Y - face.A.Y);
            bed = Mathf.Max(bed, height);
        }
        return bed;
    }

    private static Vector2I Bin(Vector3 p) =>
        new(Mathf.FloorToInt(p.X / CellMetres), Mathf.FloorToInt(p.Z / CellMetres));

    private void Add(Vector2I bin, Cap cap)
    {
        if (!_bins.TryGetValue(bin, out var caps))
            _bins[bin] = caps = [];
        caps.Add(cap);
    }
}
