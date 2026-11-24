using Godot;
using System;

[Tool]
public partial class BridgeMotion : RefCounted
{
    public const float RiderSideTolerance = 0.14f;
    public const float MaxLoadDepression = 0.25f;
    public const float FootprintFalloff = 56.0f;
    private const float SwayDamping = 1.7f;
    private const float SwayAngularFrequency = 2.25f;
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
    private float _crosswind;
    private float _swayRate;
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

    public void Tick(float windSeconds, float crosswind, float loadProgress, float riderSeconds)
    {
        Clock += windSeconds;
        AdvanceSway(windSeconds, crosswind);
        if (loadProgress >= 0.0f)
        {
            RiderAt = loadProgress;
        }
        RiderLoad = Mathf.MoveToward(RiderLoad, loadProgress >= 0.0f ? 1.0f : 0.0f, riderSeconds * WeightResponse);
    }

    private void AdvanceSway(float delta, float target)
    {
        // The deck rings down after a passing load. A steady load leaves it at rest.
        float offset = _crosswind - target;
        float quadrature = (_swayRate + SwayDamping * offset) / SwayAngularFrequency;
        float decay = Mathf.Exp(-SwayDamping * delta);
        float cosine = Mathf.Cos(SwayAngularFrequency * delta), sine = Mathf.Sin(SwayAngularFrequency * delta);
        _crosswind = target + decay * (offset * cosine + quadrature * sine);
        _swayRate = decay * (_swayRate * cosine - (SwayDamping * quadrature + SwayAngularFrequency * offset) * sine);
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
        var heave = 0.06f * _crosswind * _crosswind;
        var footfall = Mathf.Exp(-FootprintFalloff * (u - RiderAt) * (u - RiderAt)) * RiderLoad;
        var sway = _crosswind * 0.42f;
        return RestingPoint(u) + envelope * (Across * sway + Vector3.Up * (heave - MaxLoadDepression * footfall));
    }

    public Vector3 Bank(float u)
    {
        var roll = Mathf.Sin(Mathf.Pi * SuspendedProgress(u)) * _crosswind * 0.077f;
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
