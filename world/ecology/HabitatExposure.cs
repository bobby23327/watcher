using Godot;
using System.Collections.Generic;

public partial class HabitatExposure : RefCounted
{
    private const float ProbeOffset = 0.045f;
    private const float CellMeters = 2f;
    private const float MinProjectedArea = 0.000001f;
    private readonly Dictionary<Vector2I, List<VerticalFace>> _cells = [];

    private readonly record struct VerticalFace(Vector2 Origin, Vector2 AB, Vector2 AC, Vector3 Heights, float Area)
    {
        internal float HeightAt(Vector2 point)
        {
            Vector2 ray = point - Origin;
            float u = ray.Cross(AC) / Area, v = AB.Cross(ray) / Area;
            if (u < 0f || v < 0f || u + v > 1f) return float.PositiveInfinity;
            return Heights.X + Heights.Y * u + Heights.Z * v;
        }
    }

    public void AddMesh(Mesh mesh, Transform3D pose)
    {
        var points = mesh.GetFaces();
        for (int i = 0; i < points.Length; i += 3)
            Add(new DetailFace(pose * points[i], pose * points[i + 1], pose * points[i + 2]));
    }

    internal void Add(DetailFace face)
    {
        Vector2 a = SiteLayout.Horizontal(face.A), b = SiteLayout.Horizontal(face.B), c = SiteLayout.Horizontal(face.C);
        Vector2 ab = b - a, ac = c - a;
        float area = ab.Cross(ac);
        if (Mathf.Abs(area) < MinProjectedArea) return;
        var entry = new VerticalFace(a, ab, ac, new(face.A.Y, face.B.Y - face.A.Y, face.C.Y - face.A.Y), area);
        Vector2I lo = Cell(a.Min(b).Min(c)), hi = Cell(a.Max(b).Max(c));
        for (int x = lo.X; x <= hi.X; x++)
        for (int y = lo.Y; y <= hi.Y; y++)
        {
            var key = new Vector2I(x, y);
            if (!_cells.TryGetValue(key, out var faces)) _cells.Add(key, faces = []);
            faces.Add(entry);
        }
    }

    public bool IsExposed(Vector3 anchor, Vector3 outward)
    {
        var point = anchor + outward * ProbeOffset;
        Vector2 xz = SiteLayout.Horizontal(point);
        if (!_cells.TryGetValue(Cell(xz), out var faces)) return true;
        int rockLayers = 0;
        foreach (var face in faces)
        {
            float hit = face.HeightAt(xz);
            if (!float.IsFinite(hit) || hit <= point.Y) continue;
            // Entrances and exits above an open arch cancel, while overlapping solids each contribute an exit.
            rockLayers += face.Area > 0f ? 1 : -1;
        }
        return rockLayers <= 0;
    }

    private static Vector2I Cell(Vector2 point) => (Vector2I)(point / CellMeters).Floor();
}
