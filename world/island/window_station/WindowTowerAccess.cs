using Godot;
using System.Collections.Generic;

internal static class WindowTowerAccess
{
    internal const float Scale = 1.32f;
    internal static readonly Vector3 PorchLanding = new(0, 0.02f, 4.89f);
    private const int FlightSamples = 64;
    private const float StairRadius = 2.70f;
    private const float WatchRoomFloor = 5f;
    private const float LanternFloor = 12f;

    internal static Transform3D Pose(Vector3 axis, Vector3 summitLanding)
    {
        var approach = summitLanding - axis;
        float yaw = Mathf.Atan2(approach.X, approach.Z);
        return new Transform3D(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * Scale), axis);
    }

    internal static Vector3[] ToLantern(Vector3[] summit, Transform3D tower)
    {
        var feet = new List<Vector3>(summit);
        foreach (var local in new[] { PorchLanding, new Vector3(0, 0.02f, 3.40f), new(0, 0.02f, 1.65f),
            new(1.46f, 0.02f, 0.82f), new(1.70f, 0.02f, 0), new(2.20f, 0.02f, -0.55f),
            new(StairRadius, 0.02f, -0.32f), new(StairRadius, 0.02f, 0) })
            feet.Add(tower * local);
        AddFlight(feet, tower, 0f, WatchRoomFloor);
        AddFlight(feet, tower, WatchRoomFloor, LanternFloor);
        return feet.ToArray();
    }

    private static void AddFlight(List<Vector3> feet, Transform3D tower, float bottom, float top)
    {
        for (int i = 1; i <= FlightSamples; i++)
        {
            float fraction = (float)i / FlightSamples;
            float angle = fraction * Mathf.Tau;
            feet.Add(tower * new Vector3(Mathf.Cos(angle) * StairRadius, Mathf.Lerp(bottom, top, fraction),
                Mathf.Sin(angle) * StairRadius));
        }
    }
}
