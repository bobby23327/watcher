using Godot;
using System;
using System.Linq;

internal sealed class SkylightVisibility(PhysicsDirectSpaceState3D space) : IDisposable
{
    internal const uint OccluderLayer = 1u << 31;
    private const int RayCount = 96;
    private const float RayBiasMeters = 0.035f;
    private const float RayReachMeters = 512f;
    private const float GoldenAngle = 2.39996323f;
    private static readonly Vector3[] Directions = Enumerable.Range(0, RayCount).Select(SkyDirection).ToArray();
    // A grazing sample must not supply full skylight to a face pointing into the ground.
    private static readonly float MinimumIncident = Directions.Sum(ray => ray.Y * Mathf.Sqrt(ray.Y)) * 0.25f;
    private readonly PhysicsRayQueryParameters3D _ray = new()
    {
        CollisionMask = OccluderLayer, HitBackFaces = true,
    };

    internal byte Sample(Vector3 position, Vector3 normal, Vector3 faceNormal)
    {
        _ray.From = position + faceNormal * RayBiasMeters;
        float incident = 0f, visible = 0f;
        foreach (var direction in Directions)
        {
            float weight = normal.Dot(direction);
            if (weight <= 0f) continue;
            weight *= Mathf.Sqrt(direction.Y);
            _ray.To = _ray.From + direction * RayReachMeters;
            using var hit = space.IntersectRay(_ray);
            incident += weight;
            if (hit.Count == 0) visible += weight;
        }
        return (byte)Mathf.RoundToInt(255f * (visible / Mathf.Max(MinimumIncident, incident)));
    }

    private static Vector3 SkyDirection(int i)
    {
        float y = (i + 0.5f) / RayCount;
        float radius = Mathf.Sqrt(1f - y * y);
        return new(radius * Mathf.Cos(GoldenAngle * i), y, radius * Mathf.Sin(GoldenAngle * i));
    }

    public void Dispose() => _ray.Dispose();
}
