using Godot;
using Watcher.Domain.Weather;

internal sealed class RainWhiteout
{
    private const float RiseSeconds = 0.22f, ReleaseSeconds = 0.55f, DurationSeconds = 1.5f;
    private Vector3 _origin;
    private float _age = DurationSeconds;
    private bool _wasStrong;

    internal Vector4 Advance(float seconds, Vector3 position, bool strong)
    {
        if (seconds > 0f)
        {
            _age = Mathf.Min(DurationSeconds, _age + seconds);
            if (strong && !_wasStrong && _age >= DurationSeconds) (_origin, _age) = (position, 0f);
            _wasStrong = strong;
        }
        if (_age >= DurationSeconds) return Vector4.Zero;
        float strength = RainFieldMath.Smooth(0f, RiseSeconds, _age)
            * (1f - RainFieldMath.Smooth(ReleaseSeconds, DurationSeconds, _age));
        return new(_origin.X, _origin.Y, _origin.Z, strength);
    }

    internal void Rebase(Vector2 shift) => _origin += new Vector3(shift.X, 0f, shift.Y);

    internal void Clear() => (_age, _wasStrong) = (DurationSeconds, false);
}
