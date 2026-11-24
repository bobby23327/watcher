using Godot;
using System;

// Fractional saturation of exposed surfaces. Times are compressed for a patrol on foot.
public sealed class RainWater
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

    internal void CopyFrom(RainWater source) => (Ground, Pool, Walls) = (source.Ground, source.Pool, source.Walls);

    internal bool Matches(RainWater other) => Ground == other.Ground && Pool == other.Pool && Walls == other.Walls;

    public void Advance(AirConditions air, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        float rain = air.RainRate / ReferenceRainRate;
        float drying = 1f + air.WindSpeed / 40f;
        float capacity = Mathf.Min(rain, 1f);
        float speed = capacity > Ground ? rain / SoakSeconds : drying / GroundDrySeconds;
        float next = Mathf.MoveToward(Ground, capacity, speed * seconds);
        FillBasin(rain, next, speed, seconds);
        Ground = next;
        var incoming = -air.Velocity / Weather.RainFallSpeed;
        Walls = new Vector4(Wall(Walls.X, incoming.X), Wall(Walls.Y, -incoming.X),
            Wall(Walls.Z, incoming.Y), Wall(Walls.W, -incoming.Y));

        float Wall(float stored, float facing)
        {
            float delivery = rain * (0.07f + Mathf.Max(0, facing));
            float target = Mathf.Min(1, delivery);
            return Mathf.MoveToward(stored, target, seconds * (target > stored ? delivery / SoakSeconds : drying / WallDrySeconds));
        }
    }

    private void FillBasin(float rain, float nextGround, float speed, float seconds)
    {
        bool startedCollecting = Ground >= RunoffThreshold;
        bool endsCollecting = nextGround >= RunoffThreshold;
        float initialSeconds = startedCollecting == endsCollecting ? seconds : Mathf.Abs(RunoffThreshold - Ground) / speed;
        // An empty basin cannot bank drainage against rain that arrives later in the same step.
        AdvancePool(startedCollecting, initialSeconds);
        AdvancePool(endsCollecting, seconds - initialSeconds);

        void AdvancePool(bool collecting, float duration)
        {
            float runoff = collecting ? rain / BasinFillSeconds : 0;
            Pool = Mathf.Clamp(Pool + duration * (runoff - 1f / DrainSeconds), 0, 1);
        }
    }
}
