using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Routes;

public partial class Walkway : RefCounted
{
    public const float MaxRise = 0.235f;
    public const float MaxGoing = 0.62f;
    public static readonly Color Ashlar = new Color(0.22f, 0.22f, 0.202f);
    public const float ChippedEdge = 0.046f;
    public const float StoneDepth = 0.47f;
    public MeshBuilder Stairs = new MeshBuilder();
    public MeshBuilder Ramp = new MeshBuilder();
    public Linework Lines = new Linework();
    public RandomNumberGenerator Random = new RandomNumberGenerator();

    public void Build(RoutePlan plan, BedrockBearing bed)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var points = RouteProfile.LocalLine(plan.WalkingLine);
        BuildMasonry(points, plan.MasonrySeed, bed);
        Lines.Build(points, plan.RailingSide, plan.CableCount, plan.Clearance);
        if (plan.Sill is { } sill) StationSill.Seat(this, sill, bed);
    }

    public void BuildMasonry(Vector3[] points, int seedValue, BedrockBearing bed)
    {
        if (!(points.Length >= 2))
            throw new ArgumentException("A walkway needs at least two points.", nameof(points));
        Random.Seed = (ulong)seedValue;
        var edges = new List<Vector3>();
        for (int i = 0; i < points.Length; i++)
        {
            edges.Add(SideAt(points, i));
        }
        for (int i = 0; i < points.Length - 1; i++)
        {
            CutFlight(points[i], points[i + 1], edges[i], edges[i + 1], bed);
        }
        MasonryFooting.CloseEnd(Stairs, bed, points[0] - edges[0], points[0] + edges[0]);
        MasonryFooting.CloseEnd(Stairs, bed, points[^1] + edges[^1], points[^1] - edges[^1]);
    }

    public Vector3 SideAt(Vector3[] points, int index)
    {
        var start = Mathf.Max(0, index - 1);
        var end = Mathf.Min(points.Length - 1, index + 1);
        var before = Vector3.Up.Cross(points[index] - points[start]).Normalized();
        var after = Vector3.Up.Cross(points[end] - points[index]).Normalized();
        var miter = (before + after).Normalized();
        var projection = miter.Dot(index < points.Length - 1 ? after : before);
        return miter * (SiteLayout.PathHalfWidth / Mathf.Max(0.5f, projection));
    }

    public void CutFlight(Vector3 a, Vector3 b, Vector3 sideA, Vector3 sideB, BedrockBearing bed)
    {
        var offset = b - a;
        var run = new Vector2(offset.X, offset.Z).Length();
        if (!(run > 0.05f))
            throw new InvalidOperationException("Adjacent landings need more than 0.05 m of horizontal separation.");
        ValidateTurn(a, b, sideA, sideB);
        var count = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(offset.Y) / MaxRise, run / MaxGoing));
        for (int i = 0; i < count; i++)
        {
            var start = (float)i / count;
            var end = (float)(i + 1) / count;
            var height = Mathf.Lerp(a.Y, b.Y, (start + end) * 0.5f);
            var left0 = (a - sideA).Lerp(b - sideB, start);
            var right0 = (a + sideA).Lerp(b + sideB, start);
            var left1 = (a - sideA).Lerp(b - sideB, end);
            var right1 = (a + sideA).Lerp(b + sideB, end);
            var mid0 = a.Lerp(b, start);
            var mid1 = a.Lerp(b, end);
            Ramp.Quad(right0, mid0, mid1, right1, Colors.White);
            Ramp.Quad(mid0, left0, left1, mid1, Colors.White);
            MasonryFooting.Lay(Stairs, bed, left0, right0, left1, right1);
            PlaceCourse(Level(left0, height), Level(right0, height), Level(left1, height), Level(right1, height));
        }
    }

    private static void ValidateTurn(Vector3 a, Vector3 b, Vector3 sideA, Vector3 sideB)
    {
        var direction = (b - a).Slide(Vector3.Up).Normalized();
        float inner = (b - sideB - (a - sideA)).Dot(direction);
        float outer = (b + sideB - (a + sideA)).Dot(direction);
        if (Mathf.Min(inner, outer) <= 0.0f)
            throw new ArgumentException($"The landing turn at {a} folds its inner tread. Spread the adjacent survey points.");
    }

    public Vector3 Level(Vector3 point, float height)
    {
        return new Vector3(point.X, height, point.Z);
    }

    public void PlaceCourse(Vector3 left0, Vector3 right0, Vector3 left1, Vector3 right1)
    {
        if (Random.Randf() > 0.51f)
        {
            Tread(new Vector3[] { left0, right0, right1, left1 });
            return;
        }
        var seam = Random.RandfRange(0.3f, 0.7f);
        var gap = 0.004f;
        Tread(new Vector3[] { left0, left0.Lerp(right0, seam - gap), left1.Lerp(right1, seam - gap), left1 });
        Tread(new Vector3[] { left0.Lerp(right0, seam + gap), right0, right1, left1.Lerp(right1, seam + gap) });
    }

    public void Tread(Vector3[] corners)
    {
        var outline = new List<Vector3>();
        var centre = Vector3.Zero;
        for (int i = 0; i < corners.Length; i++)
        {
            var corner = corners[i];
            var cut = ChippedEdge * Random.RandfRange(0.5f, 1.0f);
            outline.Add(corner.MoveToward(corners[Mathf.PosMod(i - 1, corners.Length)], cut));
            outline.Add(corner.MoveToward(corners[(i + 1) % corners.Length], cut));
            centre += corner / corners.Length;
        }
        var color = Ashlar * Random.RandfRange(0.78f, 1.2f);
        for (int i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            var lipA = centre.Lerp(a, 1.016f) - Vector3.Up * 0.029f;
            var lipB = centre.Lerp(b, 1.016f) - Vector3.Up * 0.029f;
            Stairs.Triangle(centre, b, a, color);
            Stairs.Quad(lipA, a, b, lipB, color.Lightened(0.09f));
            Stairs.Quad(lipA - Vector3.Up * StoneDepth, lipA, lipB, lipB - Vector3.Up * StoneDepth, color.Darkened(0.38f));
        }
    }
}
