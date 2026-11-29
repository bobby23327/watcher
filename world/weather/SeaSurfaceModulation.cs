using Godot;
using System;

[Flags]
internal enum SeaSurfaceKind { None = 0, ShortWaveDamp = 1, WhaleFootprint = 2, Bioluminescence = 4 }

internal readonly record struct SeaSurfacePatch(SeaSurfaceKind Kind, Vector2 ChartXZ, float Radius, float Intensity,
    float Parameter = 0f, float Secondary = 0f, float Phase = 0f)
{
    internal bool Active => Kind != SeaSurfaceKind.None && Intensity > 0f;

    internal void Validate(SeaSurfaceKind expected)
    {
        if (this == default) return;
        if (Kind != expected) throw new ArgumentException($"The {expected} surface slot cannot hold {Kind}.");
        if (!ChartXZ.IsFinite() || !float.IsFinite(Radius) || Radius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(Radius), "A sea surface patch requires a finite center and positive radius.");
        if (!(Intensity >= 0f && Intensity <= 1f)) throw new ArgumentOutOfRangeException(nameof(Intensity));
        if (!float.IsFinite(Parameter) || !float.IsFinite(Secondary) || !float.IsFinite(Phase)
            || (Kind == SeaSurfaceKind.Bioluminescence && Parameter <= 0f)
            || (Kind == SeaSurfaceKind.WhaleFootprint && Parameter < 0f))
            throw new ArgumentOutOfRangeException(nameof(Parameter), "A sea surface patch requires finite parameters, a positive light width and a nonnegative footprint age.");
    }

    internal void Pack(Span<Vector4> slots, int offset)
    {
        slots[offset] = new(ChartXZ.X, ChartXZ.Y, Radius, Intensity);
        slots[offset + 1] = new(Parameter, Secondary, Mathf.Cos(Phase), Mathf.Sin(Phase));
    }
}

internal readonly record struct SeaSurfaceFrame(SeaSurfacePatch FirstDamp, SeaSurfacePatch SecondDamp,
    SeaSurfacePatch Footprint, SeaSurfacePatch Light)
{
    // Keep the mask and physical ring constants with sea_surface_modulation.gdshaderinc.
    internal const int PayloadVectors = 8;
    private const float SlickCoreFraction = 0.44f, FootprintCoreFraction = 0.62f;
    private const float RingExpansionSeconds = 10f, RingFadeStart = 2f, RingFadeEnd = 12f;
    private const float RingStartRadius = 0.28f, RingEndRadius = 0.94f, RingWidthFraction = 0.14f;
    private const float RingMaximumHeightM = 0.036f, RingHeightToHalfWidth = 0.08f;
    private const float RingFullGridSpacingM = 0.9f, RingLastGridSpacingM = 3.2f;
    private const float WindDampWeight = 0.22f, FootprintChopWeight = 0.46f, FootprintRippleWeight = 0.92f;

    internal SeaSurfaceKind Mask => (FirstDamp.Active || SecondDamp.Active ? SeaSurfaceKind.ShortWaveDamp : 0)
        | (Footprint.Active ? SeaSurfaceKind.WhaleFootprint : 0) | (Light.Active ? SeaSurfaceKind.Bioluminescence : 0);

    internal void Validate()
    {
        FirstDamp.Validate(SeaSurfaceKind.ShortWaveDamp);
        SecondDamp.Validate(SeaSurfaceKind.ShortWaveDamp);
        Footprint.Validate(SeaSurfaceKind.WhaleFootprint);
        Light.Validate(SeaSurfaceKind.Bioluminescence);
    }

    internal void Pack(Span<Vector4> slots)
    {
        FirstDamp.Pack(slots, 0);
        SecondDamp.Pack(slots, 2);
        Footprint.Pack(slots, 4);
        Light.Pack(slots, 6);
    }

    internal SeaSurfaceWaves SampleWaves(Vector2 chartXZ, float gridSpan)
    {
        float slick = 1f - (1f - DampAt(FirstDamp, chartXZ, SlickCoreFraction)) * (1f - DampAt(SecondDamp, chartXZ, SlickCoreFraction));
        float footprint = DampAt(Footprint, chartXZ, FootprintCoreFraction);
        float residual = 1f - slick;
        var reductions = new Vector3(WindDampWeight * slick,
            1f - residual * (1f - FootprintChopWeight * footprint), 1f - residual * (1f - FootprintRippleWeight * footprint));
        return new(reductions, RingHeightAt(chartXZ, gridSpan));
    }

    private static float DampAt(SeaSurfacePatch patch, Vector2 chartXZ, float coreFraction)
    {
        if (!patch.Active) return 0f;
        float distanceSquared = patch.ChartXZ.DistanceSquaredTo(chartXZ);
        if (distanceSquared >= patch.Radius * patch.Radius) return 0f;
        float distance = Mathf.Sqrt(distanceSquared) / patch.Radius;
        return patch.Intensity * (1f - Mathf.SmoothStep(coreFraction, 1f, distance));
    }

    private float RingHeightAt(Vector2 chartXZ, float gridSpan)
    {
        float age = Footprint.Parameter;
        if (!Footprint.Active || age >= RingFadeEnd || gridSpan >= RingLastGridSpacingM) return 0f;
        float radius = Footprint.Radius * Mathf.Lerp(RingStartRadius, RingEndRadius, Mathf.Min(1f, age / RingExpansionSeconds));
        float width = Footprint.Radius * RingWidthFraction;
        float distanceSquared = Footprint.ChartXZ.DistanceSquaredTo(chartXZ);
        if (distanceSquared <= (radius - width) * (radius - width) || distanceSquared >= (radius + width) * (radius + width)) return 0f;
        float offset = (Mathf.Sqrt(distanceSquared) - radius) / width;
        float envelope = 1f - offset * offset;
        float life = 1f - Mathf.SmoothStep(RingFadeStart, RingFadeEnd, age);
        float resolved = 1f - Mathf.SmoothStep(RingFullGridSpacingM, RingLastGridSpacingM, gridSpan);
        float magnitude = Mathf.Min(RingMaximumHeightM, RingHeightToHalfWidth * width) * Footprint.Intensity;
        return magnitude * life * resolved * envelope * envelope * Mathf.Cos(Mathf.Pi * offset);
    }
}

internal readonly record struct SeaSurfaceWaves(Vector3 ShortDamping, float RingHeight);
