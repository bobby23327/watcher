using Godot;
using System.Collections.Generic;

internal sealed class WindSeaHistory
{
    private const float DirectionResponseSeconds = 2.6f;
    private const float SettledFraction = 0.00001f;
    private FftSeaSpectrum _targetSpectrum;
    private Vector2 _heading;
    private float _storm;
    private float _remaining;
    private IReadOnlyList<Vector4> _target;
    private IReadOnlyList<Vector4> _current;

    internal WindSeaHistory(FftSeaSpectrum initial, Vector2 heading)
    {
        _heading = heading;
        _targetSpectrum = initial;
        _current = _target = initial.DirectionalSeeds(0);
    }

    internal IReadOnlyList<Vector4> Advance(Vector2 heading, float storm, float seconds)
    {
        if (!heading.IsEqualApprox(_heading) || !Mathf.IsEqualApprox(storm, _storm))
            Retarget(heading, storm);
        if (seconds <= 0 || _current == _target) return _current;
        float retain = Mathf.Exp(-seconds / DirectionResponseSeconds);
        _remaining *= retain;
        if (_remaining < SettledFraction) return _current = _target;
        var next = new Vector4[_target.Count];
        for (int i = 0; i < next.Length; i++)
            next[i] = BlendPower(_target[i], _current[i], retain);
        // Published arrays are immutable while the FFT workers sample them.
        return _current = next;
    }

    private void Retarget(Vector2 heading, float storm)
    {
        if (!heading.IsEqualApprox(_heading))
            _targetSpectrum = _targetSpectrum.WithLocalWind(heading);
        _heading = heading;
        _storm = storm;
        _target = _targetSpectrum.DirectionalSeeds(storm);
        _remaining = 1.0f;
    }

    private static Vector4 BlendPower(Vector4 target, Vector4 old, float retain)
    {
        var power = (target * target).Lerp(old * old, retain);
        var phase = (target + old).Sign();
        return phase * new Vector4(Mathf.Sqrt(power.X), Mathf.Sqrt(power.Y), Mathf.Sqrt(power.Z), Mathf.Sqrt(power.W));
    }
}
