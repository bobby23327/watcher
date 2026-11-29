using Godot;
using System;

[Flags]
public enum SeaHabitat
{
    None = 0,
    Kelp = 1,
    Driftwood = 2,
    Container = 4,
    Canister = 8,
    Fog = 16,
    Ice = 32,
    Whale = 64,
    Seal = 128,
    Bioluminescence = 256,
}

[GlobalClass]
public partial class WorldHydrographyArea : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public Rect2 Bounds { get; set; }
    [Export] public SeaHabitat Habitat { get; set; }
    [Export] public Vector2 Transport { get; set; }
    [Export] public float DepthMeters { get; set; }
    [Export] public float Density { get; set; } = 1f;

    internal bool Supports(SeaHabitat habitat, Vector2 at) => (Habitat & habitat) != 0 && Bounds.HasPoint(at);
}
