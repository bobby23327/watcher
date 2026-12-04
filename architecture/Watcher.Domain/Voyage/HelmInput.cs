using System;

namespace Watcher.Domain.Voyage;

public readonly record struct HelmInput(float Dt, float SteerInput = 0f, bool HasWheelTarget = false,
    float WheelTarget = 0f, float SpeedNorm = 0f, float SeaState = 0f, float Tension = 0f, float HullRollVel = 0f)
{
    internal void Validate()
    {
        if (!float.IsFinite(Dt)) throw new ArgumentOutOfRangeException(nameof(Dt));
        if (!float.IsFinite(HullRollVel)) throw new ArgumentOutOfRangeException(nameof(HullRollVel));
        RequireRange(SteerInput, -1f, nameof(SteerInput));
        RequireRange(WheelTarget, -1f, nameof(WheelTarget));
        RequireRange(SpeedNorm, 0f, nameof(SpeedNorm));
        RequireRange(SeaState, 0f, nameof(SeaState));
        RequireRange(Tension, 0f, nameof(Tension));
    }

    private static void RequireRange(float value, float minimum, string name)
    {
        if (!float.IsFinite(value) || value < minimum || value > 1f) throw new ArgumentOutOfRangeException(name);
    }
}
