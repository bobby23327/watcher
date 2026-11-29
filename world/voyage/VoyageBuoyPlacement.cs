using Godot;
using System;
using System.IO;

public enum VoyageBuoyKind { BellLight, WhistleSpar, MooringDrum }

[GlobalClass]
public partial class VoyageBuoyPlacement : Resource
{
    internal const float ModelScale = 2.5f;

    [Export] public string Id { get; set; } = "";
    [Export] public string RouteId { get; set; } = "";
    [Export] public VoyageBuoyKind Kind { get; set; }
    [Export] public Vector2 Anchor { get; set; }
    [Export] public float Heading { get; set; }
    [Export] public float DriftRadius { get; set; }
    [Export] public float Depth { get; set; }
    [Export] public int VariantSeed { get; set; }
    [Export] public string Label { get; set; } = "";
    [Export] public Color SignalColor { get; set; }
    [Export] public int FlashCount { get; set; }
    [Export] public float FlashPeriod { get; set; }

    internal void Validate(Rect2 bounds)
    {
        if (!VoyageBuoyLayout.IsToken(Id) || !VoyageBuoyLayout.IsToken(RouteId) || string.IsNullOrWhiteSpace(Label))
            throw new InvalidDataException($"Invalid buoy identity '{Id}' on route '{RouteId}'.");
        if (!Enum.IsDefined(Kind) || !Anchor.IsFinite() || !float.IsFinite(Heading) || Mathf.Abs(Heading) > Mathf.Pi
            || !float.IsFinite(Depth) || Depth <= 0f || !float.IsFinite(DriftRadius) || DriftRadius <= 0f
            || !bounds.Grow(-DriftRadius).HasPoint(Anchor))
            throw new InvalidDataException($"Buoy '{Id}' has invalid depth, orientation or anchor envelope.");
        if (SignalColor.A != 1f || !Unit(SignalColor.R) || !Unit(SignalColor.G) || !Unit(SignalColor.B))
            throw new InvalidDataException($"Buoy '{Id}' needs an opaque RGB signal color.");
        bool validFlashes = Kind == VoyageBuoyKind.BellLight
            ? FlashCount is 1 or 2 && float.IsFinite(FlashPeriod) && FlashPeriod > 0f
            : FlashCount == 0 && FlashPeriod == 0f;
        if (!validFlashes) throw new InvalidDataException($"Buoy '{Id}' has an invalid flash pattern.");
    }

    private static bool Unit(float component) => component >= 0f && component <= 1f;
}
