using Godot;

internal sealed class StormHeadMotion
{
    private const float WindSlamPeakDegrees = 3.6f;
    private const float WindSlamRollRatio = 0.35f;
    private const float WindSlamAttackSeconds = 0.12f;
    private const float WindSlamDecayPerSecond = 10f;
    private const float WindSlamDegreesPerSecond = 36f;
    private const float PressureMotionGain = 0.65f;
    private const float RecoilDegreesAtFullLoad = 1.95f;
    private float _stepAge, _stepDepth;
    private float _roll, _gustFov, _tremorTime;
    private float _pressure, _pressureAge, _recoil;
    private Vector3 _slamAngle, _slamStart, _slamPeak;
    private float _slamAge;
    internal void Pressure(float load) { _pressure = load * PressureMotionGain; _pressureAge = 0; }
    internal void Recoil(float load) => _recoil = Mathf.Max(_recoil, RecoilDegreesAtFullLoad * load);
    internal Vector3 Angle { get; private set; }
    internal float Drop { get; private set; }
    internal float FovOffset => _gustFov;

    internal void Reset()
    {
        _stepDepth = 0;
        _pressure = _recoil = 0;
        _slamAngle = _slamStart = _slamPeak = Vector3.Zero;
        _slamAge = 0f;
        _roll = _gustFov = Drop = _tremorTime = 0;
        Angle = Vector3.Zero;
    }

    internal void WindSlam(Vector2 viewWind)
    {
        var wind = WindSlamPeakDegrees * viewWind.LimitLength();
        _slamStart = _slamAngle;
        _slamPeak = new(wind.Y, -wind.X, -WindSlamRollRatio * wind.X);
        _slamAge = 0f;
    }

    internal void OnFootfall(float load)
    {
        _stepAge = 0;
        _stepDepth = load * 0.034f;
    }

    internal void Advance(float delta, PatrolExposure exposure, float side, float telescopeRaise, float openAir)
    {
        _tremorTime += delta;
        _stepAge += delta;
        float step = Mathf.SmoothStep(0, 0.08f, _stepAge) * (1 - Mathf.SmoothStep(0.08f, 0.38f, _stepAge));
        Drop = _stepDepth * step * openAir;
        float peak = exposure.Gale * Mathf.SmoothStep(0.25f, 0.78f, exposure.Gust);
        _gustFov = Mathf.Lerp(_gustFov, 3.5f * peak, 1f - Mathf.Exp(-6f * delta));
        _roll = Mathf.Lerp(_roll, 2.7f * exposure.GustLoad * side, 1f - Mathf.Exp(-3.6f * delta));
        float tremor = telescopeRaise * peak * 0.24f * openAir;
        _pressureAge += delta;
        float pulse = _pressure * Mathf.Sin(Mathf.Tau * 19 * _pressureAge) * Mathf.Exp(-18 * _pressureAge);
        AdvanceWindSlam(delta);
        var angle = new Vector3(tremor * Mathf.Sin(_tremorTime * 17.3f) + _recoil + pulse,
            tremor * Mathf.Sin(_tremorTime * 13.1f), _roll * openAir);
        Angle = (angle + _slamAngle * openAir) * (Mathf.Pi / 180f);
        _recoil *= Mathf.Exp(-20 * delta);
    }

    private void AdvanceWindSlam(float delta)
    {
        _slamAge += delta;
        var target = _slamAge <= WindSlamAttackSeconds
            ? _slamStart.Lerp(_slamPeak, Mathf.SmoothStep(0f, WindSlamAttackSeconds, _slamAge))
            : _slamPeak * Mathf.Exp(-WindSlamDecayPerSecond * (_slamAge - WindSlamAttackSeconds));
        _slamAngle = _slamAngle.MoveToward(target, WindSlamDegreesPerSecond * delta);
    }
}
