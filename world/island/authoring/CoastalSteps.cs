using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class CoastalSteps : RefCounted
{
    private const int MainMasonrySeed = 11453, SatelliteMasonrySeed = 95418;
    private const int ThresholdRows = 3, LookoutFacets = 11;
    private const float ThresholdDepth = 1.42f, DeckOverlap = 0.14f;
    public const float LookoutRadius = 2.08f;
    private static readonly Color TerraceStone = new(0.181f, 0.19f, 0.173f);
    public Walkway Flight { get; } = new();

    public void MainApproach(BedrockBearing bed)
    {
        var direction = (CoastalLayout.MainLanding - CoastalLayout.SatelliteLanding - CoastalLayout.SatelliteOrigin).Normalized();
        var route = FromThreshold(CoastalLayout.MainApproach.Reverse(), CoastalLayout.MainLanding, direction);
        route.Reverse();
        Flight.BuildMasonry(route.ToArray(), MainMasonrySeed, bed);
        Threshold(CoastalLayout.MainLanding, direction, bed);
    }

    public void SatelliteTrail(BedrockBearing bed)
    {
        var direction = (CoastalLayout.SatelliteLanding + CoastalLayout.SatelliteOrigin - CoastalLayout.MainLanding).Normalized();
        var route = FromThreshold(CoastalLayout.SatelliteClimb, CoastalLayout.SatelliteLanding, direction);
        var entry = (route[^2] - CoastalLayout.Lookout).Slide(Vector3.Up).Normalized();
        float halfAngle = Mathf.Asin(SiteLayout.PathHalfWidth / LookoutRadius);
        route[^1] = CoastalLayout.Lookout + entry * (Mathf.Cos(halfAngle) * LookoutRadius);
        Flight.BuildMasonry(route.ToArray(), SatelliteMasonrySeed, bed);
        Threshold(CoastalLayout.SatelliteLanding, direction, bed);
        Lookout(CoastalLayout.Lookout, Mathf.Atan2(entry.Z, entry.X), halfAngle, bed);
    }

    private static List<Vector3> FromThreshold(IEnumerable<Vector3> survey, Vector3 front, Vector3 inland)
    {
        var seam = front + inland * (ThresholdDepth - DeckOverlap);
        List<Vector3> route = [seam, seam + inland * 0.24f];
        route.AddRange(survey.SkipWhile(p => (p - seam).Dot(inland) < 1.1f));
        if (route.Count < 3)
            throw new ArgumentException("The surveyed flight must clear the bridge abutment.", nameof(survey));
        return route;
    }

    private void Threshold(Vector3 front, Vector3 inland, BedrockBearing bed)
    {
        var across = Vector3.Up.Cross(inland) * 1.64f;
        var outer = front - inland * DeckOverlap;
        for (int row = 0; row < ThresholdRows; row++)
        {
            var near = outer + inland * (ThresholdDepth * row / ThresholdRows);
            var far = outer + inland * (ThresholdDepth * (row + 1) / ThresholdRows);
            MasonryFooting.Lay(Flight.Stairs, bed, near - across, near + across, far - across, far + across);
            Flight.PlaceCourse(near - across, near + across, far - across, far + across);
        }
        var back = outer + inland * ThresholdDepth;
        MasonryFooting.CloseEnd(Flight.Stairs, bed, outer - across, outer + across);
        MasonryFooting.CloseEnd(Flight.Stairs, bed, back + across, back - across);
        Flight.Ramp.Quad(outer + across, outer - across, back - across, back + across, Colors.White);
    }

    private void Lookout(Vector3 centre, float bearing, float halfAngle, BedrockBearing bed)
    {
        var rim = new Vector3[LookoutFacets];
        float arc = Mathf.Tau - 2f * halfAngle;
        for (int i = 0; i < rim.Length; i++)
        {
            var xz = Vector2.FromAngle(bearing + halfAngle + arc * i / (rim.Length - 1)) * LookoutRadius;
            rim[i] = centre + new Vector3(xz.X, 0f, xz.Y);
        }
        for (int i = 0; i < rim.Length; i++)
            LookoutWedge(centre, rim[i], rim[(i + 1) % rim.Length], bed);
    }

    private void LookoutWedge(Vector3 centre, Vector3 a, Vector3 b, BedrockBearing bed)
    {
        var inset = centre.Lerp(a, 0.48f);
        var outer = centre.Lerp(b, 0.48f);
        Flight.Tread([inset, a, b, outer]);
        Flight.Stairs.Triangle(centre, outer, inset, TerraceStone);
        Flight.Ramp.Triangle(centre, b, a, Colors.White);
        var recess = Vector3.Down * 0.035f;
        Flight.Stairs.Triangle(centre + recess, b + recess, a + recess, TerraceStone.Darkened(0.5f));
        var lowA = a with { Y = Mathf.Min(bed.Seat(a), a.Y) - 0.16f };
        var lowB = b with { Y = Mathf.Min(bed.Seat(b), b.Y) - 0.16f };
        Flight.Stairs.Quad(lowA, a + recess, b + recess, lowB, TerraceStone.Darkened(0.32f));
    }
}
