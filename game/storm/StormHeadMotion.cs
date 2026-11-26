using Godot;

internal sealed class StormHeadMotion
{
    private float _stepAge, _stepDepth;
    private float _roll, _gustFov, _tremorTime;
    private float _pressure, _pressureAge, _recoil;
    private Vector2 _slam;
    internal void Pressure(float load) { _pressure = load; _pressureAge = 0; }
    internal void Recoil(float load) => _recoil = Mathf.Max(_recoil, 3f * load);
    internal void WindSlam(Vector2 viewWind) => _slam = 3.6f * viewWind.LimitLength();
    internal Vector3 Angle { get; private set; }
    internal float Drop { get; private set; }
    internal float FovOffset => _gustFov;

    internal void Reset()
    {
        _stepDepth = 0;
        _pressure = _recoil = 0;
        _slam = Vector2.Zero;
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
        _pressureAge += delta;
        float pulse = _pressure * Mathf.Sin(Mathf.Tau * 19 * _pressureAge) * Mathf.Exp(-18 * _pressureAge);
        Angle = new Vector3(tremor * Mathf.Sin(_tremorTime * 17.3f) + _recoil + pulse + _slam.Y,
            tremor * Mathf.Sin(_tremorTime * 13.1f) - _slam.X, _roll - 0.35f * _slam.X) * (Mathf.Pi / 180f);
        _recoil *= Mathf.Exp(-20 * delta);
        _slam *= Mathf.Exp(-10 * delta);
    }
}
