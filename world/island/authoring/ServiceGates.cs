using Godot;

public static class ServiceGates
{
    // The porch door swings across the apron; its outward travel and the keeper's chair share this approach.
    private static readonly Rect2 Porch = new(-2.70f, 2.95f, 5.55f, 3.95f);
    private static readonly Vector3[] Forks = [new(-6.3f,21.45f,4.6f), CoastalLayout.MainApproach[0], new(2.5f,13,15.9f), CoastalLayout.BeachAccess[0], CoastalLayout.BeachAccess[1]];
    private const float GateRadius = 1.26f;

    public static bool IsOpen(Vector3 a, Vector3 b)
    {
        var start = SiteLayout.Horizontal(a);
        var end = SiteLayout.Horizontal(b);
        if (Mathf.Min(a.Y, b.Y) > 20f && OverlapsPorch(start, end)) return true;
        foreach (var fork in Forks)
        {
            Vector2 near = start.IsEqualApprox(end) ? start :
                Geometry2D.GetClosestPointToSegment(SiteLayout.Horizontal(fork), start, end);
            if (near.DistanceTo(SiteLayout.Horizontal(fork)) < GateRadius &&
                Mathf.Min(a.Y, b.Y) <= fork.Y + 1.6f && Mathf.Max(a.Y, b.Y) >= fork.Y - 0.6f)
                return true;
        }
        return false;
    }

    private static bool OverlapsPorch(Vector2 a, Vector2 b) =>
        Mathf.Max(a.X,b.X) >= Porch.Position.X && Mathf.Min(a.X,b.X) <= Porch.End.X &&
        Mathf.Max(a.Y,b.Y) >= Porch.Position.Y && Mathf.Min(a.Y,b.Y) <= Porch.End.Y;
}
