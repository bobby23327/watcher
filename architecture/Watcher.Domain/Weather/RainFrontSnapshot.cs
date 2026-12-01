namespace Watcher.Domain.Weather;

public readonly record struct RainFrontSnapshot(float East, float South, float PlaneMetres, float Strength,
    float BroadPhase, float FinePhase, float SlowPhase, float GustPhase)
{
    public float RateAt(float east, float south)
    {
        float normal = RainFieldMath.Axis(east, south, East, South);
        float alongKm = RainFieldMath.Axis(east, south, -South, East) * 0.001f;
        return RainFieldMath.WallRate(PlaneMetres - normal, normal, alongKm, Strength,
            BroadPhase, FinePhase, SlowPhase, GustPhase);
    }
}
