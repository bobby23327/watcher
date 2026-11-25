using System;
using System.Numerics;

namespace Watcher.Domain.Coast;

public sealed class ShoalCirculation
{
    public Vector2 Radii { get; }
    public Vector2 EddyCenter { get; }
    public Vector2 Speeds { get; }
    public float Wander { get; }
    public float Frequency { get; }
    public float Spin { get; }
    public float EddyRadiusSquared { get; }

    public ShoalCirculation(Vector2 radii, Vector2 eddyCenter, Vector2 speeds, float wander, float frequency, float spin, float radiusSquared)
    {
        if (!float.IsFinite(radii.LengthSquared()) || radii.X <= 0 || radii.Y <= 0) throw new ArgumentOutOfRangeException(nameof(radii));
        if (!float.IsFinite(eddyCenter.LengthSquared())) throw new ArgumentOutOfRangeException(nameof(eddyCenter));
        if (!float.IsFinite(speeds.LengthSquared()) || speeds.X < 0 || speeds.Y < speeds.X) throw new ArgumentOutOfRangeException(nameof(speeds));
        if (!float.IsFinite(radiusSquared) || radiusSquared <= 0) throw new ArgumentOutOfRangeException(nameof(radiusSquared));
        if (!float.IsFinite(wander) || !float.IsFinite(frequency) || !float.IsFinite(spin)) throw new ArgumentException("Invalid eddy motion.");
        Radii = radii;
        EddyCenter = eddyCenter;
        Speeds = speeds;
        Wander = wander;
        Frequency = frequency;
        Spin = spin;
        EddyRadiusSquared = radiusSquared;
    }

    public Vector2 VelocityAt(CoastXZ position, Vector2 wind, float clock, float storm)
    {
        var ellipse = position.Point / Radii;
        float radiusSq = MathF.Max(1, ellipse.LengthSquared());
        var radial = ellipse / MathF.Sqrt(radiusSq);
        var incoming = wind / Radii;
        var deflected = incoming + (incoming - 2 * radial * Vector2.Dot(incoming, radial)) / radiusSq;
        var wake = Eddy(position.Point, wind, clock, -1) + Eddy(position.Point, wind, clock, 1);
        return (deflected * Radii + wake) * (Speeds.X + (Speeds.Y - Speeds.X) * storm);
    }

    private Vector2 Eddy(Vector2 point, Vector2 wind, float clock, int flank)
    {
        float wander = Wander * MathF.Sin(clock * Frequency + flank);
        var offset = point - wind * (EddyCenter.X + wander) - new Vector2(-wind.Y, wind.X) * (EddyCenter.Y * flank);
        return new Vector2(-offset.Y, offset.X) * (flank * Spin * MathF.Exp(-offset.LengthSquared() / EddyRadiusSquared));
    }
}
