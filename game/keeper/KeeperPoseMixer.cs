using Godot;

internal enum KeeperBaseMotion { Ground, Air, Ladder, Water, Helm }

internal readonly record struct KeeperBodySample(KeeperMotionFrame Frame, KeeperFootPose Left, KeeperFootPose Right)
{
    internal KeeperBodySample Blend(KeeperBodySample to, float weight) =>
        new(Frame.Blend(to.Frame, weight), Left.Blend(to.Left, weight), Right.Blend(to.Right, weight));
}

internal sealed class KeeperPoseMixer
{
    private const float StepTransition = .18f, LadderTransition = .22f, WaterTransition = .28f;
    private KeeperBodySample _from, _last;
    private float _age, _duration;
    private KeeperBaseMotion _mode;
    private bool _ready;

    // Interruptions start from the pose actually presented, including a partially blended exit.
    internal KeeperBodySample Advance(KeeperBaseMotion mode, KeeperBodySample target, bool reset, float dt)
    {
        if (reset || !_ready)
        {
            _ready = true;
            _mode = mode;
            _age = _duration = 0;
            return _last = target;
        }
        if (_mode != mode)
        {
            _duration = TransitionTime(_mode, mode);
            _mode = mode;
            _from = _last;
            _age = 0;
        }
        _age = Mathf.Min(_age + dt, _duration);
        return _last = _age < _duration
            ? _from.Blend(target, Mathf.SmoothStep(0, _duration, _age))
            : target;
    }

    private static float TransitionTime(KeeperBaseMotion from, KeeperBaseMotion to)
    {
        if (from == KeeperBaseMotion.Water || to == KeeperBaseMotion.Water) return WaterTransition;
        if (from == KeeperBaseMotion.Ladder || to == KeeperBaseMotion.Ladder) return LadderTransition;
        return StepTransition;
    }
}
