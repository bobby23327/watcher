using Godot;

public partial class SiteLayout : RefCounted
{
    public enum RouteFootprint { WalkingSurface, Excavation }

    public static readonly Vector2 IslandRadii = new Vector2(31.0f, 21.5f);
    public const float PathHalfWidth = 1.04f;
    public const float RockUnderTread = 0.68f;
    public const float PadClearance = 0.105f;
    public static readonly Godot.Collections.Array<RouteProfile> Routes = new()
    {
        GD.Load<RouteProfile>("res://world/island/routes/north.tres"),
        GD.Load<RouteProfile>("res://world/island/routes/west.tres"),
        GD.Load<RouteProfile>("res://world/island/routes/east.tres"),
        GD.Load<RouteProfile>("res://world/island/routes/south.tres"),
        GD.Load<RouteProfile>("res://world/island/routes/dock.tres")
    };
    // A pad describes its x/z centre, half extents and finished walking elevation.
    public static readonly Godot.Collections.Array<Godot.Collections.Array> StationPads = new()
    {
        new Godot.Collections.Array { new Vector2(0, 0), new Vector2(4.8f, 5.1f), 22.0f },
        new Godot.Collections.Array { new Vector2(-2.2f, -14.7f), new Vector2(8.25f, 3.7f), 18.0f },
        new Godot.Collections.Array { new Vector2(-24.5f, 2), new Vector2(0.9f, 1.6f), 15.0f },
        new Godot.Collections.Array { new Vector2(23, -2), new Vector2(3.6f, 3.75f), 19.0f },
        new Godot.Collections.Array { new Vector2(8, 13), new Vector2(4.6f, 3.25f), 13.0f },
        new Godot.Collections.Array { new Vector2(2, 21.1f), new Vector2(1.5f, 1.05f), 2.0f }
    };

    public static Vector2 Horizontal(Vector3 point)
    {
        return new Vector2(point.X, point.Z);
    }

    public static float FootprintRadius(Vector2 point)
    {
        var scaled = point / IslandRadii;
        var theta = scaled.Angle();
        var outline = 1.0f + 0.035f * Mathf.Sin(theta * 5 + 1.2f) + 0.055f * Mathf.Sin(theta * 3 - 0.45f);
        outline += 0.028f * Mathf.Cos(theta * 8 + 0.2f) + 0.018f * Mathf.Sin(theta * 13);
        return scaled.Length() / outline;
    }

    public static bool UnderWestBridge(Vector2 point)
    {
        return point.X < -25.0f && Mathf.Abs(point.Y - 2.0f) < 3.2f;
    }

    public static float PadEdge(Vector2 point, Godot.Collections.Array pad)
    {
        Vector2 delta = (point - (Vector2)pad[0]).Abs() - (Vector2)pad[1];
        return Mathf.Max(delta.X, delta.Y);
    }

    public static float LocalSurface(Vector2 point, float elevation)
    {
        foreach (Godot.Collections.Array pad in StationPads)
        {
            var distance = PadEdge(point, pad);
            var influence = 1.0f - Mathf.SmoothStep(0.1f, 2.2f, distance);
            elevation = Mathf.Lerp(elevation, (float)pad[2] - PadClearance, influence);
        }
        return CarveRoutes(point, elevation);
    }

    public static Vector2 ClosestRouteGrade(Vector2 point) => ClosestGrade(point, RouteFootprint.WalkingSurface);

    public static Vector2 ClosestCutGrade(Vector2 point) => ClosestGrade(point, RouteFootprint.Excavation);

    private static Vector2 ClosestGrade(Vector2 point, RouteFootprint footprint)
    {
        var solution = new Vector2(float.PositiveInfinity, 0.0f);
        foreach (var profile in Routes)
        {
            Vector3[] route = footprint == RouteFootprint.Excavation ? profile.ExcavationLine : profile.Waypoints;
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
        foreach (Godot.Collections.Array pad in StationPads)
        {
            if (PadEdge(point, pad) < 0.75f)
                return true;
        }
        foreach (var profile in Routes)
        {
            Vector3[] route = footprint == RouteFootprint.Excavation ? profile.ExcavationLine : profile.Waypoints;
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
