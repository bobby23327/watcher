using Godot;
using System;

internal sealed class WindSeaHistory
{
    private const float DirectionResponseSeconds = 2.6f;
    private const float SettledFraction = 0.00001f;
    private readonly FftSeaSpectrum.DirectionalWeights _direction;
    private Vector2 _heading;
    private float _storm;
    private float _remaining;
    private readonly Vector4[] _target;
    private readonly Vector4[] _current;

    internal WindSeaHistory(FftSeaSpectrum initial, Vector2 heading)
    {
        _heading = heading;
        _direction = new(initial);
        _target = new Vector4[initial.SeedsModes.Count];
        _direction.WriteWindTarget(0f, _target);
        _current = (Vector4[])_target.Clone();
    }

    internal void Advance(Vector2 heading, float storm, float seconds, Span<Vector4> snapshot)
    {
        if (snapshot.Length != _current.Length) throw new ArgumentException("Snapshot storage must cover the wind sea.", nameof(snapshot));
        if (!heading.IsEqualApprox(_heading) || !Mathf.IsEqualApprox(storm, _storm))
            Retarget(heading, storm);
        if (seconds > 0 && _remaining > 0) BlendTowardTarget(seconds);
        _current.AsSpan().CopyTo(snapshot);
    }

    private void BlendTowardTarget(float seconds)
    {
        float retain = Mathf.Exp(-seconds / DirectionResponseSeconds);
        _remaining *= retain;
        if (_remaining < SettledFraction)
        {
            _target.AsSpan().CopyTo(_current);
            _remaining = 0;
            return;
        }
        for (int i = 0; i < _current.Length; i++)
            _current[i] = BlendPower(_target[i], _current[i], retain);
    }

    private void Retarget(Vector2 heading, float storm)
    {
        if (!heading.IsEqualApprox(_heading))
            _direction.Retarget(heading);
        _heading = heading;
        _storm = storm;
        _direction.WriteWindTarget(storm, _target);
        _remaining = 1.0f;
    }

    private static Vector4 BlendPower(Vector4 target, Vector4 old, float retain)
    {
        var power = (target * target).Lerp(old * old, retain);
        var phase = (target + old).Sign();
        return phase * new Vector4(Mathf.Sqrt(power.X), Mathf.Sqrt(power.Y), Mathf.Sqrt(power.Z), Mathf.Sqrt(power.W));
    }
}
