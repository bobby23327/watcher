using Godot;
using System.Linq;
using System.Collections.Generic;
using Watcher.Domain.Routes;

public partial class SiteLayout : RefCounted
{
    public enum RouteFootprint { WalkingSurface, Excavation }

    public static readonly Vector2 IslandRadii = new(36, 27);
    private static readonly Vector2 OriginalRadii = new(31, 21.5f);
    public const float PathHalfWidth = 1.04f;
    public const float RockUnderTread = 0.68f;
    public const float PadClearance = 0.105f;
    private static readonly IslandRouteCatalog Catalog = GD.Load<IslandRouteCatalog>("res://world/island/routes/island_routes.tres")
        ?? throw new System.InvalidOperationException("The island needs an authored route catalog.");
    public static Godot.Collections.Array<RouteProfile> Routes => Catalog.Routes;
    private static readonly (JunctionSurvey Junctions, IReadOnlyList<RoutePlan> Routes) Survey = Catalog.Compile();
    internal static JunctionSurvey Junctions => Survey.Junctions;
    internal static IReadOnlyList<RoutePlan> Plans => Survey.Routes;
    private static readonly Vector3[][] WalkingLines = Plans.Select(plan => RouteProfile.LocalLine(plan.WalkingLine)).ToArray();
    private static readonly Vector3[][] Cuts = Plans.Select(plan => RouteProfile.LocalLine(plan.ExcavationLine)).ToArray();

    public static Vector2 Horizontal(Vector3 point)
    {
        return new Vector2(point.X, point.Z);
    }

    public static float FootprintRadius(Vector2 point)
    {
        Vector2 direction = (point / OriginalRadii).Normalized();
        float east = Mathf.SmoothStep(-0.15f, 0.85f, direction.X);
        float north = Mathf.SmoothStep(-0.2f, 0.8f, -direction.Y) * Mathf.SmoothStep(-0.28f, 0.28f, direction.X);
        var radii = OriginalRadii + (IslandRadii - OriginalRadii) * new Vector2(east, north);
        var scaled = point / radii;
        var theta = scaled.Angle();
        var outline = 1.0f + 0.035f * Mathf.Sin(theta * 5 + 1.2f) + 0.055f * Mathf.Sin(theta * 3 - 0.45f);
        outline += 0.028f * Mathf.Cos(theta * 8 + 0.2f) + 0.018f * Mathf.Sin(theta * 13);
        return scaled.Length() / outline;
    }

    public static bool UnderWestBridge(Vector2 point)
    {
        return point.X < -25.0f && Mathf.Abs(point.Y - 2.0f) < 3.2f;
    }

    public static float PadEdge(Vector2 point, Aabb pad)
    {
        Vector2 delta = (point - Horizontal(pad.GetCenter())).Abs() - Horizontal(pad.Size) * 0.5f;
        return Mathf.Max(delta.X, delta.Y);
    }

    public static float LocalSurface(Vector2 point, float elevation)
    {
        foreach (var pad in Catalog.StationPads)
        {
            var distance = PadEdge(point, pad);
            var influence = 1.0f - Mathf.SmoothStep(0.1f, 2.2f, distance);
            elevation = Mathf.Lerp(elevation, pad.Position.Y - PadClearance, influence);
        }
        return CarveRoutes(point, elevation);
    }

    public static Vector2 ClosestRouteGrade(Vector2 point) => ClosestGrade(point, RouteFootprint.WalkingSurface);

    public static Vector2 ClosestCutGrade(Vector2 point) => ClosestGrade(point, RouteFootprint.Excavation);

    private static Vector2 ClosestGrade(Vector2 point, RouteFootprint footprint)
    {
        var solution = new Vector2(float.PositiveInfinity, 0.0f);
        foreach (var route in footprint == RouteFootprint.Excavation ? Cuts : WalkingLines)
        {
            for (int i = 0; i < route.Length - 1; i++)
            {
                var a = Horizontal(route[i]);
                var b = Horizontal(route[i + 1]);
                var fraction = Mathf.Clamp((point - a).Dot(b - a) / (b - a).LengthSquared(), 0, 1);
                var offset = point.DistanceTo(a.Lerp(b, fraction));
                if (offset < solution.X)
                {
                    solution = new Vector2(offset, Mathf.Lerp(route[i].Y, route[i + 1].Y, fraction));
                }
            }
        }
        return solution;
    }

    public static float CarveRoutes(Vector2 point, float elevation)
    {
        var grade = ClosestCutGrade(point);
        var blend = Mathf.SmoothStep(PathHalfWidth + 0.42f, PathHalfWidth + 2.15f, grade.X);
        return Mathf.Lerp(grade.Y - RockUnderTread, elevation, blend);
    }

    public static bool ReservedSurface(Vector2 point, RouteFootprint footprint = RouteFootprint.WalkingSurface)
    {
        if (IslandRegions.Main.Reserved(point)) return true;
        foreach (var pad in Catalog.StationPads)
        {
            if (PadEdge(point, pad) < 0.75f)
                return true;
        }
        foreach (var route in footprint == RouteFootprint.Excavation ? Cuts : WalkingLines)
        {
            for (int i = 0; i < route.Length - 1; i++)
            {
                var closest = Geometry2D.GetClosestPointToSegment(point, Horizontal(route[i]), Horizontal(route[i + 1]));
                if (point.DistanceTo(closest) < PathHalfWidth + 0.65f)
                    return true;
            }
        }
        return false;
    }
}
