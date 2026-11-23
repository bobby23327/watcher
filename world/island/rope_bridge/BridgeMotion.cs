using Godot;
using System;

[Tool]
public partial class BridgeMotion : RefCounted
{
    public enum MarineState
    {
        BlueHour,
        Squall,
        DeadCalm,
    }

    public static readonly Godot.Collections.Array<float> StateWind = new() { 0.2f, 1.0f, 0.024f };
    public const float RiderSideTolerance = 0.14f;
    public const float MaxLoadDepression = 0.25f;
    public const float FootprintFalloff = 56.0f;
    public const float WeatherResponse = 0.23f;
    public const float WeightResponse = 1.9f;
    public const float RiderReach = 0.38f;
    public Vector3 Origin = Vector3.Zero;
    public Vector3 Destination = Vector3.Back;
    public float Sag = 2.15f;
    public float Width = 1.36f;
    public Vector3 Horizontal = Vector3.Back;
    public Vector3 Across = Vector3.Right;
    public float HorizontalLength = 1.0f;
    public float LandingFraction = 0.05f;
    public float Wind = 0.2f;
    public float TargetWind = 0.2f;
    public float RiderLoad = 0.0f;
    public float RiderAt = 0.5f;
    public float Clock = 0.0f;

    public void Configure(Vector3 a, Vector3 b, float dip, float deckWidth, int bays)
    {
        var run = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        if (!(run.Length() > 2.0f))
            throw new InvalidOperationException("Suspension bridge anchors need a horizontal span over two metres.");
        Origin = a;
        Destination = b;
        Sag = dip;
        Width = deckWidth;
        if (!(bays >= 3))
            throw new InvalidOperationException("Two fixed shore bays need at least one suspended bay between them.");
        LandingFraction = 1.0f / bays;
        HorizontalLength = run.Length();
        Horizontal = run / HorizontalLength;
        Across = Vector3.Up.Cross(Horizontal);
    }

    public Error SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(MarineState), mode))
            return Error.InvalidParameter;
        TargetWind = StateWind[mode];
        return Error.Ok;
    }

    public void Tick(float delta, float loadProgress)
    {
        Clock += delta;
        Wind = Mathf.MoveToward(Wind, TargetWind, delta * WeatherResponse);
        if (loadProgress >= 0.0f)
        {
            RiderAt = loadProgress;
        }
        RiderLoad = Mathf.MoveToward(RiderLoad, loadProgress >= 0.0f ? 1.0f : 0.0f, delta * WeightResponse);
    }

    public Vector3 RestingPoint(float u)
    {
        var t = SuspendedProgress(u);
        return Origin.Lerp(Destination, u) - Vector3.Up * (4.0f * Sag * t * (1.0f - t));
    }

    private float SuspendedProgress(float u)
    {
        // A level bearing bay must cover each rock lip while a capsule straddles timber and stone.
        return Mathf.Clamp((u - LandingFraction) / (1.0f - 2.0f * LandingFraction), 0.0f, 1.0f);
    }

    public Vector3 Point(float u)
    {
        if (u <= 0.0f)
            return Origin;
        if (u >= 1.0f)
            return Destination;
        var envelope = Mathf.Sin(Mathf.Pi * SuspendedProgress(u));
        var gust = Mathf.Sin(Clock * 1.2f + u * 1.8f) + 0.28f * Mathf.Sin(Clock * 2.27f - u * 3.4f);
        var heave = Mathf.Sin(Clock * 1.67f - u * 2.2f) * 0.086f * Wind;
        var footfall = Mathf.Exp(-FootprintFalloff * (u - RiderAt) * (u - RiderAt)) * RiderLoad;
        return RestingPoint(u) + envelope * (Across * gust * Wind * 0.42f + Vector3.Up * (heave - MaxLoadDepression * footfall));
    }

    public Vector3 Bank(float u)
    {
        var roll = Mathf.Sin(Mathf.Pi * SuspendedProgress(u)) * Wind * 0.077f * Mathf.Sin(Clock * 1.54f + u * 2.86f);
        return Across.Rotated(Horizontal, roll);
    }

    public float RiderProgress(Vector3 localFeet)
    {
        var u = (localFeet - Origin).Dot(Horizontal) / HorizontalLength;
        if (u <= 0.0f || u >= 1.0f)
            return -1.0f;
        var offset = localFeet - Point(u);
        if (Mathf.Abs(offset.Dot(Across)) > Width * 0.5f + RiderSideTolerance)
            return -1.0f;
        if (Mathf.Abs(offset.Y) > RiderReach)
            return -1.0f;
        return u;
    }
}
