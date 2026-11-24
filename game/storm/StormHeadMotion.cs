using Godot;

internal sealed class StormHeadMotion
{
    private float _stepAge, _stepDepth;
    private float _roll, _gustFov, _tremorTime;
    internal Vector3 Angle { get; private set; }
    internal float Drop { get; private set; }
    internal float FovOffset => _gustFov;

    internal void Reset()
    {
        _stepDepth = 0;
        _roll = _gustFov = Drop = _tremorTime = 0;
        Angle = Vector3.Zero;
    }

    internal void OnFootfall(float load)
    {
        _stepAge = 0;
        _stepDepth = load * 0.034f;
    }

    internal void Advance(float delta, PatrolExposure exposure, float side, float observing)
    {
        _tremorTime += delta;
        _stepAge += delta;
        float step = Mathf.SmoothStep(0, 0.08f, _stepAge) * (1 - Mathf.SmoothStep(0.08f, 0.38f, _stepAge));
        Drop = _stepDepth * step;
        float peak = exposure.Gale * Mathf.SmoothStep(0.25f, 0.78f, exposure.Gust);
        _gustFov = Mathf.Lerp(_gustFov, 3.5f * peak, 1f - Mathf.Exp(-6f * delta));
        _roll = Mathf.Lerp(_roll, 2.7f * exposure.GustLoad * side, 1f - Mathf.Exp(-3.6f * delta));
        float tremor = observing * peak * 0.24f;
        Angle = new Vector3(tremor * Mathf.Sin(_tremorTime * 17.3f),
            tremor * Mathf.Sin(_tremorTime * 13.1f), _roll) * (Mathf.Pi / 180f);
    }
}
