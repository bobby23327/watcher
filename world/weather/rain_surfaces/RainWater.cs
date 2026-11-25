using Godot;
using Watcher.Domain.Environment;

public sealed class RainWater
{
    private readonly SurfaceSaturation _water = new();
    public const float ReferenceRainRate = SurfaceSaturation.ReferenceRainRate;
    public float Ground => _water.Ground;
    public float Pool => _water.Pool;
    public Vector4 Walls => new(_water.Walls.X, _water.Walls.Y, _water.Walls.Z, _water.Walls.W);

    internal void CopyFrom(RainWater source) => _water.CopyFrom(source._water);
    internal bool Matches(RainWater other) => _water.Matches(other._water);

    public void Advance(AirConditions air, float seconds)
    {
        var incoming = -air.Velocity / Weather.RainFallSpeed;
        _water.Advance(air.RainRate, air.WindSpeed, new(incoming.X, incoming.Y), seconds);
    }
}
