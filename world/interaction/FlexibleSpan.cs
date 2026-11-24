using Godot;
using System;

// A tensioned span bows sideways between two fixed supports.
public sealed class FlexibleSpan
{
    private readonly Node3D _frame;
    private readonly float _travel;
    private readonly float _frequency;
    private readonly float _decay;
    private Vector3 _start;
    private Vector3 _along;
    private Vector3 _side;
    private float _offset;
    private float _speed;
    private float _push;
    private float _windOffset;
    private const float RestDisplacement = 0.0001f;
    private const float RestSpeed = 0.001f;

    public FlexibleSpan(Node3D frame, float travel, float frequencyHz, float decay)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!(travel > 0 && frequencyHz > 0 && decay > 0))
            throw new ArgumentException("A flexible span requires positive travel, frequency and damping.");
        (_frame, _travel, _frequency, _decay) = (frame, travel, Mathf.Tau * frequencyHz, decay);
    }

    public void SetAnchors(Vector3 start, Vector3 end)
    {
        var run = (end - start).Slide(Vector3.Up);
        if (run.IsZeroApprox())
            throw new ArgumentException("A lateral railing needs horizontally separated anchors.");
        _start = start;
        _along = run / run.LengthSquared();
        _side = Vector3.Up.Cross(run).Normalized();
    }

    public Vector3 Deflection(float fraction) => _side * (Mathf.Clamp(_offset + _windOffset, -_travel, _travel) * Weight(fraction));

    private static float Weight(float fraction)
    {
        float t = Mathf.Clamp(fraction, 0, 1);
        return 4 * t * (1 - t);
    }

    public void Push(PlayerContact contact)
    {
        var speed = Mathf.Max(0, -contact.RelativeVelocity.Dot(contact.Normal));
        var lateral = -contact.Normal.Dot((_frame.GlobalBasis * _side).Normalized());
        var fraction = (_frame.ToLocal(contact.Position) - _start).Dot(_along);
        var push = speed * lateral * Weight(fraction);
        // Several slide contacts may describe the same impact on neighbouring shapes.
        if (Mathf.Abs(push) > Mathf.Abs(_push))
            _push = push;
    }

    public bool Advance(float delta, float environmentDelta, Vector3 windDisplacement)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delta);
        bool windMoved = AdvanceWind(environmentDelta, windDisplacement);
        if (_offset == 0 && _speed == 0 && _push == 0)
            return windMoved;
        if (_push > 0) _speed = Mathf.Max(_speed, _push);
        if (_push < 0) _speed = Mathf.Min(_speed, _push);
        _push = 0;
        // Integrate the damped oscillator analytically so rebound is independent of the physics tick rate.
        float fade = Mathf.Exp(-_decay * delta);
        float sin = Mathf.Sin(_frequency * delta), cos = Mathf.Cos(_frequency * delta);
        float quadrature = (_speed + _decay * _offset) / _frequency;
        var next = fade * (_offset * cos + quadrature * sin);
        _speed = fade * _frequency * (quadrature * cos - _offset * sin) - _decay * next;
        _offset = Mathf.Clamp(next, -_travel, _travel);
        if (_offset != next) _speed = 0;
        if (Mathf.Abs(_offset) < RestDisplacement && Mathf.Abs(_speed) < RestSpeed)
            (_offset, _speed) = (0, 0);
        return true;
    }

    private bool AdvanceWind(float elapsed, Vector3 displacement)
    {
        if (elapsed == 0 || (_windOffset == 0 && displacement == Vector3.Zero)) return false;
        var target = displacement.Dot((_frame.GlobalBasis * _side).Normalized());
        var previous = _windOffset;
        _windOffset = Mathf.Lerp(target, previous, Mathf.Exp(-_decay * elapsed));
        if (Mathf.Abs(_windOffset - target) < RestDisplacement) _windOffset = target;
        return _windOffset != previous;
    }
}
