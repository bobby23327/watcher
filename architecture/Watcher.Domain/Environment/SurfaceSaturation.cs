using System;
using System.Numerics;

namespace Watcher.Domain.Environment;

// Fractional saturation of exposed surfaces. Times are compressed for a patrol on foot.
public sealed class SurfaceSaturation
{
    public const float ReferenceRainRate = 40f;
    private const float SoakSeconds = 7f;
    private const float GroundDrySeconds = 85f;
    private const float WallDrySeconds = 53f;
    private const float BasinFillSeconds = 13f;
    private const float DrainSeconds = 27f;
    private const float RunoffThreshold = 0.55f;

    public float Ground { get; private set; }
    public float Pool { get; private set; }
    // Outward normals +X, -X, +Z, -Z retain their water independently when the wind turns.
    public Vector4 Walls { get; private set; }

    public void CopyFrom(SurfaceSaturation source) => (Ground, Pool, Walls) = (source.Ground, source.Pool, source.Walls);

    public bool Matches(SurfaceSaturation other) => Ground == other.Ground && Pool == other.Pool && Walls == other.Walls;

    public void Advance(float rainRate, float windSpeed, Vector2 incoming, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!float.IsFinite(rainRate) || rainRate < 0 || rainRate > 100) throw new ArgumentOutOfRangeException(nameof(rainRate));
        if (!float.IsFinite(windSpeed) || windSpeed < 0) throw new ArgumentOutOfRangeException(nameof(windSpeed));
        if (!float.IsFinite(incoming.X) || !float.IsFinite(incoming.Y)) throw new ArgumentOutOfRangeException(nameof(incoming));
        float rain = rainRate / ReferenceRainRate;
        float drying = 1f + windSpeed / 40f;
        float capacity = MathF.Min(rain, 1f);
        float speed = capacity > Ground ? rain / SoakSeconds : drying / GroundDrySeconds;
        float next = MoveToward(Ground, capacity, speed * seconds);
        FillBasin(rain, next, speed, seconds);
        Ground = next;
        Walls = new Vector4(Wall(Walls.X, incoming.X), Wall(Walls.Y, -incoming.X),
            Wall(Walls.Z, incoming.Y), Wall(Walls.W, -incoming.Y));

        float Wall(float stored, float facing)
        {
            float delivery = rain * (0.07f + MathF.Max(0, facing));
            float target = MathF.Min(1, delivery);
            return MoveToward(stored, target, seconds * (target > stored ? delivery / SoakSeconds : drying / WallDrySeconds));
        }
    }

    private static float MoveToward(float from, float target, float step) =>
        from <= target ? MathF.Min(from + step, target) : MathF.Max(from - step, target);

    private void FillBasin(float rain, float nextGround, float speed, float seconds)
    {
        bool startedCollecting = Ground >= RunoffThreshold;
        bool endsCollecting = nextGround >= RunoffThreshold;
        float initialSeconds = startedCollecting == endsCollecting ? seconds : MathF.Abs(RunoffThreshold - Ground) / speed;
        // An empty basin cannot bank drainage against rain that arrives later in the same step.
        AdvancePool(startedCollecting, initialSeconds);
        AdvancePool(endsCollecting, seconds - initialSeconds);

        void AdvancePool(bool collecting, float duration)
        {
            float runoff = collecting ? rain / BasinFillSeconds : 0;
            Pool = Math.Clamp(Pool + duration * (runoff - 1f / DrainSeconds), 0, 1);
        }
    }
}
