using Godot;
using SeaState = WatchStation.SeaState;

internal static class SeaStateAtmosphere
{
    // The shader uses squall scattering in X and dead-calm scattering in Y.
    internal static Vector2 AtmosphereBlend(this SeaState state)
    {
        var weight = SeaEquipmentProfiles.For(state).Atmosphere;
        return new(weight.X, weight.Y);
    }
}
