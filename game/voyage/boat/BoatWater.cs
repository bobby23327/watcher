using Godot;

public readonly record struct BoatWater(float Height, float Depth, Vector2 Flow, Vector2 Wind);

public enum BoatMooring
{
    Free,
    Anchored,
    Tied,
    TiedToBuoy,
}
