using System;

internal sealed class EyeTransition
{
    private float _origin, _target, _duration;
    private double _elapsed;

    internal event Action TargetChanged;
    internal float Closure { get; private set; }
    internal bool IsMoving => _elapsed < _duration;
    internal bool IsClosed => !IsMoving && Closure == 1f;
    internal bool IsOpen => !IsMoving && Closure == 0f;

    internal void Close(float seconds) => MoveTo(1f, seconds);
    internal void Open(float seconds) => MoveTo(0f, seconds);

    private void MoveTo(float target, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Eye transition duration must be finite and nonnegative.");
        if (_target == target && (seconds > 0f || !IsMoving)) return;

        _origin = Closure;
        _target = target;
        _elapsed = 0d;
        _duration = Closure == target ? 0f : seconds;
        if (_duration == 0f) Closure = target;
        TargetChanged?.Invoke();
    }

    internal void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Eye transition step must be finite and nonnegative.");
        if (!IsMoving) return;
        _elapsed = Math.Min(_elapsed + seconds, _duration);
        if (_elapsed == _duration)
        {
            Closure = _target;
            return;
        }

        float progress = (float)(_elapsed / _duration);
        float eased = progress * progress * (3f - 2f * progress);
        Closure = _origin + (_target - _origin) * eased;
    }
}
