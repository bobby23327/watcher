using Godot;
using System;

public interface IWindReceiver
{
    void SetWind(HorizontalWind wind);
}

public readonly record struct HorizontalWind
{
    public const float FairSpeed = 4;
    public const float GaleSpeed = 18;
    public const float DefaultBearing = 234;
    public static HorizontalWind SeaBreeze => new(DefaultBearing, FairSpeed);
    public float FromDegrees { get; }
    public float Speed { get; }
    // A northerly blows toward world +Z (south).
    public Vector2 Heading => Vector2.Down.Rotated(Mathf.DegToRad(FromDegrees));
    public Vector2 Velocity => Heading * Speed;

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
