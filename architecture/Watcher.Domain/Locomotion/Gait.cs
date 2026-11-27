using System;

namespace Watcher.Domain.Locomotion;

public readonly record struct Stride(bool Left, float Pace);

public sealed class Gait
{
    private const float WalkingStride = 1.18f, BriskStride = 1.62f;
    private const float WalkingSpeed = 2.4f, BriskSpeed = 4.2f;
    private const float FirstStride = 0.36f, SprintFirstStride = 0.24f;
    private float _remaining = FirstStride;
    private float _strideLength = FirstStride;
    private bool _left = true, _atRest = true;
    public float Phase => Math.Clamp(1f - _remaining / _strideLength, 0f, 1f);

    public bool TryAdvance(bool onLandFloor, float travel, float speed, out Stride step, bool sprinting = false)
    {
        if (!float.IsFinite(travel) || travel < 0) throw new ArgumentOutOfRangeException(nameof(travel));
        if (!float.IsFinite(speed) || speed < 0) throw new ArgumentOutOfRangeException(nameof(speed));
        step = default;
        if (!onLandFloor || travel == 0)
        {
            _remaining = onLandFloor ? Math.Min(_remaining, FirstStride) : FirstStride;
            _strideLength = FirstStride;
            _atRest = true;
            return false;
        }
        if (_atRest && sprinting)
        {
            _remaining = Math.Min(_remaining, SprintFirstStride);
            _strideLength = SprintFirstStride;
        }
        _atRest = false;
        _remaining -= travel;
        if (_remaining > 0) return false;
        float pace = Math.Clamp((speed - WalkingSpeed) / (BriskSpeed - WalkingSpeed), 0, 1);
        step = new(_left, pace);
        _left = !_left;
        _strideLength = WalkingStride + (BriskStride - WalkingStride) * pace;
        _remaining += _strideLength;
        return true;
    }
}
