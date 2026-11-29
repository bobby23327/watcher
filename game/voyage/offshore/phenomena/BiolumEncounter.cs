using Godot;
using System;

internal sealed class BiolumEncounter : SeaPhenomenon
{
    private const float DawnFadeNightFactor = 0.24f;
    private const float FullGlowNightFactor = 0.78f;
    private const float WindDrift = 0.008f;
    private readonly Vector2 _size;
    private readonly float _yaw;
    private float _nightVisibility;

    internal BiolumEncounter(Vector2 chartPosition, Random random, Vector2 windHeading)
        : base(SeaPhenomenonKind.Bioluminescence, chartPosition)
    {
        _size = new(Range(random, 27f, 44f), Range(random, 72f, 104f));
        _yaw = Mathf.Atan2(windHeading.X, windHeading.Y) + Range(random, -0.32f, 0.32f);
    }

    internal SeaPhenomenonPatch Patch(Vector2 origin) =>
        new(ChartPosition - origin, _size.X, _size.Y, _yaw, Opacity * _nightVisibility, Age);

    protected override void Advance(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        if (frame.StormApproaching || frame.NightFactor < DawnFadeNightFactor) Retire();
        _nightVisibility = Mathf.SmoothStep(DawnFadeNightFactor, FullGlowNightFactor, frame.NightFactor);
        ChartPosition += frame.Air.Velocity * (WindDrift * frame.Delta);
    }
}
