using System;

internal sealed class EyeTransition
{
    internal const float OpenEaseExponent = 2.4f;
    internal const float CloseEaseExponent = 2.4f;

    private float _origin, _target;
    private double _hold, _duration, _elapsed;

    internal event Action TargetChanged;
    internal float Closure { get; private set; }
    internal bool IsMoving => _elapsed < _hold + _duration;
    internal bool IsClosed => !IsMoving && Closure == 1f;
    internal bool IsOpen => !IsMoving && Closure == 0f;
    internal bool IsClosing => _target > 0f;

    internal void Close(double seconds) => MoveTo(1f, seconds);
    internal void Open(double seconds) => MoveTo(0f, seconds);

    internal void OpenFromBlack(double holdSeconds, double openSeconds)
    {
        RequireDuration(holdSeconds, nameof(holdSeconds));
        RequireDuration(openSeconds, nameof(openSeconds));
        Closure = 1f;
        _origin = 1f;
        _target = 0f;
        _hold = holdSeconds;
        _duration = openSeconds;
        _elapsed = 0d;
        if (_hold == 0d && _duration == 0d) Closure = 0f;
        TargetChanged?.Invoke();
    }

    internal static float EaseOpen(float progress) => MathF.Pow(progress, OpenEaseExponent);

    internal static float EaseClose(float progress) => 1f - MathF.Pow(1f - progress, CloseEaseExponent);

    private void MoveTo(float target, double seconds)
    {
        RequireDuration(seconds, nameof(seconds));
        if (_target == target && _hold == 0d && (seconds > 0d || !IsMoving)) return;

        _origin = Closure;
        _target = target;
        _hold = 0d;
        _elapsed = 0d;
        _duration = Closure == target ? 0d : seconds;
        if (_duration == 0d) Closure = target;
        TargetChanged?.Invoke();
    }

    internal void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Eye transition step must be finite and nonnegative.");
        if (!IsMoving) return;

        double total = _hold + _duration;
        _elapsed = Math.Min(_elapsed + seconds, total);
        if (_elapsed >= total)
        {
            Closure = _target;
            return;
        }
        if (_elapsed <= _hold)
        {
            Closure = _origin;
            return;
        }

        float progress = (float)((_elapsed - _hold) / _duration);
        // Opening eases in out of darkness and accelerates wide; closing drops heavily then lingers through the last slit.
        float eased = _target < _origin ? EaseOpen(progress) : EaseClose(progress);
        Closure = _origin + (_target - _origin) * eased;
    }

    private static void RequireDuration(double seconds, string name)
    {
        if (!double.IsFinite(seconds) || seconds < 0d)
            throw new ArgumentOutOfRangeException(name, seconds, "Eye transition duration must be finite and nonnegative.");
    }
}
