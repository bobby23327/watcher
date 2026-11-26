using Godot;

internal readonly record struct SeaWaveMotion(float Gain, float GainRate, Vector3 Offset, Vector3 Velocity)
{
    internal static SeaWaveMotion Identity => new(1, 0, Vector3.Zero, Vector3.Zero);
}
