using Godot;
using System;

public enum LightningTerminal { Sea, Cloud }

[Tool, GlobalClass]
public partial class LightningOpeningCue : Resource
{
    [Export] public float DelaySeconds { get; set; }
    [Export] public LightningTerminal Terminal { get; set; }
    [Export] public Vector2 BearingsRadians { get; set; }
    [Export] public Vector2 DistancesMeters { get; set; }

    internal OpeningStrike Compile()
    {
        if (!float.IsFinite(DelaySeconds) || DelaySeconds < 0) throw new ArgumentOutOfRangeException(nameof(DelaySeconds));
        if (!Enum.IsDefined(Terminal)) throw new ArgumentOutOfRangeException(nameof(Terminal));
        if (!BearingsRadians.IsFinite() || BearingsRadians.X > BearingsRadians.Y)
            throw new ArgumentOutOfRangeException(nameof(BearingsRadians));
        if (!DistancesMeters.IsFinite() || DistancesMeters.X < 0 || DistancesMeters.X > DistancesMeters.Y)
            throw new ArgumentOutOfRangeException(nameof(DistancesMeters));
        return new(DelaySeconds, Terminal, BearingsRadians, DistancesMeters);
    }
}

internal readonly record struct OpeningStrike(float Delay, LightningTerminal Terminal, Vector2 Bearings, Vector2 Distances);
