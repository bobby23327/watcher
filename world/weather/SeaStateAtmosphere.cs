using Godot;
using System;
using SeaState = WatchStation.SeaState;

internal static class SeaStateAtmosphere
{
    // Shader inputs carry squall intensity in X and dead-calm intensity in Y.
    public static Vector2 AtmosphereBlend(this SeaState state) => state switch
    {
        SeaState.BlueHour => Vector2.Zero,
        SeaState.Squall => Vector2.Right,
        SeaState.DeadCalm => Vector2.Down,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown sea state.")
    };
}
