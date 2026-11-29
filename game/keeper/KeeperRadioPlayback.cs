using Godot;

internal readonly record struct KeeperRadioPose(float Time, float ReleaseFrom = 0, float ReleaseBlend = 0)
{
    internal bool Active => Time > 0;

    internal KeeperMotionFrame Sample(Transform3D radio, Transform3D lantern)
    {
        var pose = KeeperRadioAnimation.Sample(Time, radio, lantern);
        if (ReleaseFrom == 0) return pose;
        var from = KeeperRadioAnimation.Sample(ReleaseFrom, radio, lantern);
        return from.Blend(KeeperRadioAnimation.Sample(KeeperRadioAnimation.LowerStart, radio, lantern), ReleaseBlend);
    }
}

internal sealed class KeeperRadioPlayback
{
    private const float RaiseRate = 1.55f, LowerRate = 1.50f;
    private MarineRadioItem _requested, _held;
    private float _time, _releaseFrom;
    private bool _direct;

    internal void Request(MarineRadioItem radio, bool pressed)
    {
        _requested = pressed ? radio : null;
        if (pressed) return;
        _direct = false;
        radio?.Use(false);
    }

    internal KeeperRadioPose Advance(MarineRadioItem radio, KeeperHand hand, bool animate, bool ready, float dt)
    {
        if (_held != radio)
        {
            _time = _releaseFrom = 0;
            _direct = false;
            _held = radio;
        }
        if (radio == null) { _requested = null; return default; }
        if (!animate) return UseWithoutLift(radio, hand);
        bool pressed = _requested == radio;
        if (_direct && pressed) return default;
        if (_releaseFrom > 0 || _time > KeeperRadioAnimation.TransmitEnd)
            return FinishRelease(dt);
        if (!pressed && _time >= KeeperRadioAnimation.TransmitStart)
        {
            radio.Use(false);
            _releaseFrom = _time;
            _time = KeeperRadioAnimation.TransmitEnd;
            return FinishRelease(dt);
        }
        return HoldOrRaise(radio, hand, pressed && (ready || _time > 0), dt);
    }

    private KeeperRadioPose HoldOrRaise(MarineRadioItem radio, KeeperHand hand, bool lift, float dt)
    {
        float rate = _time < KeeperRadioAnimation.TransmitStart ? RaiseRate : 1;
        float end = lift ? KeeperRadioAnimation.TransmitEnd : 0;
        _time = Mathf.MoveToward(_time, end, dt * rate);
        radio.Use(lift && _time >= KeeperRadioAnimation.TransmitStart, hand);
        return new(_time);
    }

    private KeeperRadioPose FinishRelease(float dt)
    {
        _time += dt * LowerRate;
        if (_time < KeeperRadioAnimation.LowerStart)
            return new(_time, _releaseFrom, Mathf.SmoothStep(KeeperRadioAnimation.TransmitEnd, KeeperRadioAnimation.LowerStart, _time));
        _releaseFrom = 0;
        if (_time >= KeeperRadioAnimation.RecoverEnd) _time = 0;
        return new(_time);
    }

    private KeeperRadioPose UseWithoutLift(MarineRadioItem radio, KeeperHand hand)
    {
        if (_time > 0) _requested = null;
        _time = _releaseFrom = 0;
        _direct = _requested == radio;
        radio.Use(_direct, hand);
        return default;
    }
}
