using Godot;
using System.Collections.Generic;

internal interface IWaterlineSection
{
    Rect2 Bounds { get; }
    // Positive is water, negative is solid, in the provider's local horizontal and vertical datum.
    float SignedAt(Vector2 point, float elevation);
    void CollectContacts(float elevation, List<WaterlineContact> contacts);
}

internal readonly record struct WaterlineContact(Vector2 Position, Vector2 Outward, float Steepness = 1f)
{
    internal Vector2? SolidSample { get; init; }

    internal static bool TryCrossing(float start, float end, out float fraction)
    {
        fraction = 0f;
        if ((start > 0f) == (end > 0f)) return false;
        fraction = start / (start - end);
        return true;
    }
}
