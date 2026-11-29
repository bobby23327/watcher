using Godot;
using System;

public enum VoyageObstacleKind
{
    Platform,
    Fortress,
    Bridge,
    Dam,
    Wreck,
    BasaltArch,
    BreathingReef,
    Magnetite,
    Blowhole,
    ReefTerrace,
    TidalNarrows,
    Atoll,
}

internal readonly record struct VoyageObstacle(
    string Id, VoyageObstacleKind Kind, int Variant, Vector2 Center, float Yaw, int Seed)
{
    internal bool IsMegastructure => Kind is >= VoyageObstacleKind.Platform and <= VoyageObstacleKind.Wreck;

    internal Vector2 HalfSize => Kind switch
    {
        VoyageObstacleKind.Platform => new(65f, 56f),
        VoyageObstacleKind.Fortress => new(48f, 39f),
        VoyageObstacleKind.Bridge => new(220f, 37f),
        VoyageObstacleKind.Dam => new(235f, 64f),
        VoyageObstacleKind.Wreck => new(118f, 46f),
        VoyageObstacleKind.BasaltArch => new(52f, 36f),
        VoyageObstacleKind.BreathingReef => new(55f, 42f),
        VoyageObstacleKind.Magnetite => new(49f, 39f),
        VoyageObstacleKind.Blowhole => new(43f, 35f),
        VoyageObstacleKind.ReefTerrace => new(67f, 45f),
        VoyageObstacleKind.TidalNarrows => new(74f, 70f),
        VoyageObstacleKind.Atoll => new(94f, 94f),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };

    internal Vector2 ToLocal(Vector2 chartPoint) => (chartPoint - Center).Rotated(Yaw);
    internal Vector2 ToChart(Vector2 localPoint) => Center + localPoint.Rotated(-Yaw);
    internal Vector2 DirectionToChart(Vector2 localDirection) => localDirection.Rotated(-Yaw);

    internal Rect2 Bounds
    {
        get
        {
            Vector2 half = HalfSize;
            Vector2 extent = DirectionToChart(new Vector2(half.X, 0f)).Abs()
                + DirectionToChart(new Vector2(0f, half.Y)).Abs();
            return new Rect2(Center - extent, extent * 2f);
        }
    }

    internal float DistanceTo(Vector2 chartPoint)
    {
        Vector2 half = HalfSize;
        return (ToLocal(chartPoint).Abs() - half).Max(Vector2.Zero).Length();
    }
}
