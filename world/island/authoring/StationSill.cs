using Godot;
using Watcher.Domain.Routes;

public static class StationSill
{
    private const float Run = 0.82f;
    private const float MaximumDrop = 0.24f;
    private const float SeatClearance = 0.015f;

    public static void Seat(Walkway flight, SillApproach sill, BedrockBearing bed)
    {
        var end = RouteProfile.LocalPoint(sill.Landing);
        var forward = (end - RouteProfile.LocalPoint(sill.Previous)).Slide(Vector3.Up).Normalized();
        var across = Vector3.Up.Cross(forward) * SiteLayout.PathHalfWidth;
        var left = end - across;
        var right = end + across;
        var outerLeft = Settle(left + forward * Run, bed);
        var outerRight = Settle(right + forward * Run, bed);
        MasonryFooting.Lay(flight.Stairs, bed, left, right, outerLeft, outerRight);
        MasonryFooting.CloseEnd(flight.Stairs, bed, outerRight, outerLeft);
        flight.Ramp.Quad(right, left, outerLeft, outerRight, Colors.White);
        for (int i = 0; i < 4; i++)
        {
            float a = i / 4f, b = (i + 1) / 4f;
            var tint = Walkway.Ashlar.Darkened(i % 2 * 0.06f);
            flight.Stairs.Quad(left.Lerp(right,b), left.Lerp(right,a), outerLeft.Lerp(outerRight,a), outerLeft.Lerp(outerRight,b), tint);
        }
    }

    private static Vector3 Settle(Vector3 point, BedrockBearing bed) =>
        point with { Y = Mathf.Clamp(bed.Seat(point) + SeatClearance, point.Y - MaximumDrop, point.Y) };
}
