using Godot;
using System;

public interface IWindReceiver
{
    void SetWind(HorizontalWind wind);
}

// Material-only receivers can coalesce sub-pixel changes from a passing storm.
public interface IVisualWindReceiver : IWindReceiver { }

public readonly record struct HorizontalWind
{
    public const float FairSpeed = 4;
    public const float GaleSpeed = 18;
    public const float DefaultBearing = 234;
    public static HorizontalWind SeaBreeze => new(DefaultBearing, FairSpeed);
    public float FromDegrees { get; }
    public float Speed { get; }
    // Meteorological bearings point into the wind. Half turns preserve exact cardinal headings.
    public Vector2 Heading
    {
        get
        {
            var (sine, cosine) = double.SinCosPi(FromDegrees / 180d);
            return new Vector2((float)-sine, (float)cosine);
        }
    }
    public Vector2 Velocity => Heading * Speed;

    internal static Vector2 TurnToward(Vector2 heading, Vector2 target, float seconds, float responseSeconds)
    {
        if (seconds == 0.0f) return heading;
        float arc = heading.AngleTo(target);
        if (Mathf.IsEqualApprox(Mathf.Abs(arc), Mathf.Pi)) arc = -Mathf.Pi;
        float remaining = Mathf.Exp(-seconds / responseSeconds);
        if (Mathf.IsZeroApprox(arc * remaining)) return target;
        return heading.Rotated(arc * (1.0f - remaining)).Normalized();
    }

    public HorizontalWind(float fromDegrees, float speed)
    {
        if (!float.IsFinite(fromDegrees) || fromDegrees < 0 || fromDegrees > 360)
            throw new ArgumentOutOfRangeException(nameof(fromDegrees));
        if (!float.IsFinite(speed) || speed < 0 || speed > 40)
            throw new ArgumentOutOfRangeException(nameof(speed));
        FromDegrees = fromDegrees % 360;
        Speed = speed;
    }
}
