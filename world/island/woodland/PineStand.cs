using Godot;
using System.Collections.Generic;

[Tool]
public partial class PineStand : RefCounted
{
    public const float SearchRadius = 3.4f;
    public const int SearchSamples = 152;
    public const float GoldenAngle = 2.3999632297f;
    public const float TrunkRadius = 0.28f;
    private const int RootCount = 7;
    private const int RootSegments = 8;
    private const float MaxRootStep = 0.18f;
    private const float MaxToeDrop = 0.6f;
    private const float ToeEmbedment = 0.025f;
    private static readonly float[] RootLengths = { 0.84f, 0.67f, 0.48f, 0.34f };

    public Vector3 FindSeat(Vector2 anchor, RockSurface rock, MeadowField field)
    {
        for (int i = 0; i < SearchSamples; i++)
        {
            var radius = SearchRadius * Mathf.Sqrt((float)i / SearchSamples);
            var xz = anchor + Vector2.FromAngle(i * GoldenAngle) * radius;
            var altitude = rock.ElevationAt(xz);
            if (!float.IsFinite(altitude))
                continue;
            var point = new Vector3(xz.X, altitude, xz.Y);
            if (StableForTree(point, rock, field))
                return point;
        }
        return Vector3.Inf;
    }

    private bool StableForTree(Vector3 point, RockSurface rock, MeadowField field)
    {
        if (!field.AllowsGrowth(point) || field.Strength(point) <= 0.02f)
            return false;
        for (int j = 0; j < 6; j++)
        {
            var direction = Vector2.FromAngle(Mathf.Tau * j / 6.0f);
            var edge = new Vector2(point.X, point.Z) + direction * TrunkRadius;
            if (Mathf.Abs(rock.ElevationAt(edge) - point.Y) > 0.21f)
                return false;
            if (!field.AllowsGrowth(point + new Vector3(direction.X, 0.0f, direction.Y) * 1.35f))
                return false;
        }
        return true;
    }

    public IEnumerable<Vector3[]> RootPaths(Vector3 seat, RockSurface rock, int seed, float treeScale)
    {
        for (int i = 0; i < RootCount; i++)
        {
            var direction = Vector2.FromAngle(i * GoldenAngle + seed % 19);
            foreach (var length in RootLengths)
            {
                var path = TraceRoot(seat, direction, length * treeScale, rock, treeScale);
                if (path.Length == 0) continue;
                yield return path;
                break;
            }
        }
    }

    private static Vector3[] TraceRoot(Vector3 seat, Vector2 direction, float reach, RockSurface rock, float scale)
    {
        var stations = new Vector3[RootSegments + 1];
        var origin = new Vector2(seat.X, seat.Z);
        var lastFloor = seat.Y;
        for (int i = 0; i <= RootSegments; i++)
        {
            var t = (float)i / RootSegments;
            var xz = origin + direction * Mathf.Lerp(0.085f * scale, reach, t)
                + direction.Orthogonal() * (0.047f * scale * Mathf.Sin(t * Mathf.Pi));
            var floor = rock.ElevationAt(xz);
            if (!float.IsFinite(floor) || Mathf.Abs(floor - lastFloor) > MaxRootStep
                || Mathf.Abs(floor - seat.Y) > MaxToeDrop) return System.Array.Empty<Vector3>();
            var heel = 0.24f * scale * Mathf.Pow(1f - t, 2.7f);
            var bed = floor + heel - ToeEmbedment * t;
            stations[i] = new Vector3(xz.X, bed, xz.Y);
            lastFloor = floor;
        }
        return stations;
    }
}
