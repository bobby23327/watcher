using System;
using System.Numerics;

namespace Watcher.Domain.Coast;

public sealed class OperatingWaters
{
    private readonly Vector2 _minimum;
    private readonly Vector2 _maximum;

    public OperatingWaters(CoastXZ minimum, Vector2 size)
    {
        _minimum = minimum.Point;
        _maximum = _minimum + size;
        if (!float.IsFinite(_minimum.LengthSquared()) || !float.IsFinite(_maximum.LengthSquared()) || size.X <= 0 || size.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Operating waters require a finite nonempty rectangle.");
    }

    public bool Contains(CoastXZ point) => point.Point.X >= _minimum.X && point.Point.X <= _maximum.X
        && point.Point.Y >= _minimum.Y && point.Point.Y <= _maximum.Y;
}
