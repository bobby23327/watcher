using System;
using System.Numerics;

namespace Watcher.Domain.Coast;

public readonly record struct WorldXZ(Vector2 Point);
public readonly record struct CoastXZ(Vector2 Point);

public sealed class CoastFrame
{
    private readonly Vector2 _origin;
    private readonly Vector2 _east;
    private readonly Vector2 _south;

    public CoastFrame(WorldXZ origin, Vector2 east)
    {
        if (!float.IsFinite(origin.Point.LengthSquared())) throw new ArgumentOutOfRangeException(nameof(origin));
        if (!float.IsFinite(east.LengthSquared()) || MathF.Abs(east.LengthSquared() - 1) > 0.00001f)
            throw new ArgumentException("The coast requires a unit horizontal axis.", nameof(east));
        _origin = origin.Point;
        _east = east;
        _south = new Vector2(-east.Y, east.X);
    }

    public CoastXZ ToCoast(WorldXZ point) => new(ToCoastDirection(point.Point - _origin));
    public WorldXZ ToWorld(CoastXZ point) => new(_origin + ToWorldDirection(point.Point));
    public Vector2 ToCoastDirection(Vector2 direction) => new(Vector2.Dot(direction, _east), Vector2.Dot(direction, _south));
    public Vector2 ToWorldDirection(Vector2 direction) => _east * direction.X + _south * direction.Y;
}
