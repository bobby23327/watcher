using Godot;
using System;

internal readonly record struct VoyagePosition(double X, float Y, double Z);

internal sealed class VoyageFrame
{
    private const int RebaseDistanceMeters = 1024;
    internal Vector2 Origin { get; private set; }

    internal Vector2 ChartPoint(Vector2 local) => Origin + local;

    internal VoyagePosition ChartPosition(Vector3 local) => new(
        (double)Origin.X + local.X, local.Y, (double)Origin.Y + local.Z);

    internal Vector3 LocalPosition(VoyagePosition position) => new(
        (float)(position.X - Origin.X), position.Y, (float)(position.Z - Origin.Y));

    internal Vector3 LocalPosition(Vector3 chart) => new(chart.X - Origin.X, chart.Y, chart.Z - Origin.Y);

    internal Vector3 RebaseNear(Vector3 local)
    {
        Vector2 offset = new(local.X, local.Z);
        if (offset.LengthSquared() < RebaseDistanceMeters * RebaseDistanceMeters) return Vector3.Zero;
        VoyagePosition chart = ChartPosition(local);
        Vector2 next = new(Snap(chart.X), Snap(chart.Z));
        Vector2 shift = Origin - next;
        Origin = next;
        return new(shift.X, 0f, shift.Y);
    }

    private static float Snap(double chartAxis) =>
        (float)(Math.Floor(chartAxis / VoyageChart.SectorMeters + 0.5) * VoyageChart.SectorMeters);
}
