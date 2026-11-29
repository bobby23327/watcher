using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct ReefColumn(float X, float Z, float Radius, float Top);

internal sealed class ReefRelief(int seed)
{
    private const int ColumnSides = 6;
    private const float RockFoot = -9f;
    private readonly Random _random = new(seed);
    internal List<ReefSolid> Solids { get; } = new();

    internal float Range(float low, float high) => Mathf.Lerp(low, high, _random.NextSingle());

    internal void Columns(bool horizon, params ReefColumn[] columns)
    {
        foreach (var column in columns) Column(column, horizon);
    }

    internal void Column(ReefColumn column, bool horizon)
    {
        var center = new Vector2(column.X + Range(-0.7f, 0.7f), column.Z + Range(-0.7f, 0.7f));
        float azimuth = Range(-0.25f, 0.25f);
        float taper = Range(0.77f, 0.98f);
        Vector2 drift = new Vector2(Range(-0.16f, 0.16f), Range(-0.14f, 0.14f)) * column.Radius;
        float summit = column.Top + Range(-0.28f, 0.28f);
        Vector3 cap = Point(center + drift, summit);
        Vector3 baseCenter = Point(center, RockFoot);
        Vector3 apex = baseCenter + (cap - baseCenter) / (1f - taper);
        Vector3 capNormal = CapNormal(column, azimuth);
        var foot = new Vector3[ColumnSides];
        var top = new Vector3[ColumnSides];
        for (int i = 0; i < ColumnSides; i++)
        {
            float angle = azimuth + Mathf.Tau * i / ColumnSides;
            Vector2 ray = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.88f)
                * (column.Radius * Range(0.92f, 1.08f));
            foot[i] = Point(center + ray, RockFoot);
            // Cutting the taper with one plane keeps the visible facets aligned with the convex collider.
            top[i] = foot[i].Lerp(apex, capNormal.Dot(cap - foot[i]) / capNormal.Dot(apex - foot[i]));
        }
        Prism(foot, top, horizon);
    }

    private static Vector3 CapNormal(ReefColumn column, float azimuth)
    {
        float bearing = azimuth * 7f + column.X * 0.23f + column.Z * 0.17f;
        float grade = Mathf.Lerp(0.056f, 0.24f, Mathf.Clamp(column.Top / 8f, 0f, 1f));
        return new(Mathf.Cos(bearing) * grade, 1f, Mathf.Sin(bearing) * grade);
    }

    internal void Band(float bottom, params (float X, float Y, float Z, float HalfWidth)[] stations)
    {
        float tone = Range(0.72f, 0.89f);
        for (int i = 1; i < stations.Length; i++)
        {
            var (x0, y0, z0, w0) = stations[i - 1];
            var (x1, y1, z1, w1) = stations[i];
            Cap(bottom, [new(x0 - w0, y0, z0), new(x0 + w0, y0, z0),
                new(x1 + w1, y1, z1), new(x1 - w1, y1, z1)], false, tone: tone);
        }
    }

    internal void Cap(float bottom, Vector3[] surface, bool horizon, bool measuresBed = true,
        float shade = 0f, float? tone = null)
    {
        var foot = new Vector3[surface.Length];
        for (int i = 0; i < surface.Length; i++) foot[i] = new(surface[i].X, bottom, surface[i].Z);
        Prism(foot, surface, horizon, measuresBed, shade, tone);
    }

    internal void Prism(Vector3[] first, Vector3[] second, bool horizon, bool measuresBed = true,
        float shade = 0f, float? tone = null)
    {
        Solids.Add(new(first, second, new Color(tone ?? Range(0.63f, 0.99f), shade, 0f), horizon, measuresBed));
    }

    internal static Vector3 Point(Vector2 position, float elevation) => new(position.X, elevation, position.Y);
    internal static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}

internal sealed class ReefSolid
{
    private readonly Vector3[] _first;
    private readonly Vector3[] _second;
    private readonly Vector3 _center;
    internal Color Pigment { get; }
    internal bool Horizon { get; }
    internal bool MeasuresBed { get; }
    internal Vector3[] Points { get; }

    internal ReefSolid(Vector3[] first, Vector3[] second, Color pigment, bool horizon, bool measuresBed)
    {
        if (first.Length < 3 || first.Length != second.Length)
            throw new ArgumentException("Reef prisms need equally sized convex end faces.");
        _first = first;
        _second = second;
        Points = [.. first, .. second];
        foreach (Vector3 point in Points) _center += point;
        _center /= Points.Length;
        Pigment = pigment;
        Horizon = horizon;
        MeasuresBed = measuresBed;
    }

    private DetailFace FacingOut(Vector3 a, Vector3 b, Vector3 c) =>
        (c - a).Cross(b - a).Dot(a - _center) >= 0f ? new(a, b, c) : new(a, c, b);

    internal IEnumerable<DetailFace> Faces()
    {
        for (int i = 1; i < _first.Length - 1; i++)
        {
            yield return FacingOut(_first[0], _first[i], _first[i + 1]);
            yield return FacingOut(_second[0], _second[i], _second[i + 1]);
        }
        for (int i = 0; i < _first.Length; i++)
        {
            int next = (i + 1) % _first.Length;
            yield return FacingOut(_first[i], _first[next], _second[next]);
            yield return FacingOut(_first[i], _second[next], _second[i]);
        }
    }

    internal void DrawOn(DetailSurface surface)
    {
        foreach (var face in Faces())
            surface.Triangle(face.A, face.B, face.C, Pigment, Pigment, Pigment, face.Normal);
    }
}
