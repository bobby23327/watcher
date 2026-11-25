using Godot;
using System;
using System.Linq;
using Watcher.Domain.Coast;

[GlobalClass]
public partial class FlotsamSupply : Resource
{
    [Export] public PackedScene[] Cargo { get; set; } = [];
    [Export] public int Seed { get; set; } = 52819;
    [Export] public int Capacity { get; set; } = 4;
    [Export] public float RoughSeaRmsM { get; set; } = 1.15f;
    [Export] public Vector2 IntervalSeconds { get; set; } = new(45, 90);
    [Export] public Rect2 SourceArea { get; set; } = new(-70, -45, 112, 104);
    [Export] public Vector2 WaterDepthM { get; set; } = new(2.5f, 12);

    [Export] public Rect2 OperatingArea { get; set; } = new(-160, -160, 320, 320);

    internal OperatingWaters Validate()
    {
        if (Cargo == null || Cargo.Length == 0 || Cargo.Any(s => s == null))
            throw new InvalidOperationException("Flotsam supply requires cargo scenes.");
        if (Capacity <= 0) throw new ArgumentOutOfRangeException(nameof(Capacity));
        if (!(RoughSeaRmsM > 0 && float.IsFinite(RoughSeaRmsM))) throw new ArgumentOutOfRangeException(nameof(RoughSeaRmsM));
        if (!OrderedPositive(IntervalSeconds) || !OrderedPositive(WaterDepthM))
            throw new InvalidOperationException("Flotsam needs positive, ordered time and depth ranges.");
        if (!SourceArea.Position.IsFinite() || !SourceArea.Size.IsFinite() || SourceArea.Size.X <= 0 || SourceArea.Size.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(SourceArea));
        var waters = new OperatingWaters(new CoastXZ(new(OperatingArea.Position.X, OperatingArea.Position.Y)), new(OperatingArea.Size.X, OperatingArea.Size.Y));
        if (!waters.Contains(new CoastXZ(new(SourceArea.Position.X, SourceArea.Position.Y))) || !waters.Contains(new CoastXZ(new(SourceArea.End.X, SourceArea.End.Y))))
            throw new ArgumentException("The supply area must be within operating waters.", nameof(SourceArea));
        return waters;
    }

    private static bool OrderedPositive(Vector2 range) => range.IsFinite() && range.X > 0 && range.Y >= range.X;
}
