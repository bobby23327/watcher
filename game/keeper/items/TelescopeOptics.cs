using Godot;

internal readonly record struct TelescopeGlassEffects(float Defocus, float Condensation, bool Dispersion);

internal sealed class TelescopeOptics
{
    internal const float ProbeRangeMeters = 80f;
    internal const float RefocusSeconds = .16f;
    private const float AcquireNearMeters = 60f, RetainNearMeters = 72f;
    private const float RefocusAttackSeconds = .024f;
    private const float CondenseSeconds = 3.4f, ClearSeconds = 2.2f;
    private const float ColdStarts = .18f, ColdSaturates = .82f;
    private const float HeavyRainStarts = .28f, HeavyRainSaturates = .72f;
    private const float ExhaleStarts = .24f, ExhalePeaks = .94f;
    private const float ExhaleClearSeconds = .68f, ExhaleMoistureDrop = .82f;
    private bool? _near;
    private float _focusRemaining, _condensation;

    internal TelescopeGlassEffects Effects
    {
        get
        {
            float attack = Mathf.SmoothStep(0f, RefocusAttackSeconds, RefocusSeconds - _focusRemaining);
            float settle = Mathf.SmoothStep(0f, RefocusSeconds, _focusRemaining);
            return new(attack * settle, _condensation, Dispersion: true);
        }
    }

    internal void Advance(float delta, PatrolExposure exposure, float breath, bool atEye)
    {
        _focusRemaining = Mathf.Max(0f, _focusRemaining - delta);
        float cold = Mathf.SmoothStep(ColdStarts, ColdSaturates, exposure.Breath);
        float rain = Mathf.SmoothStep(HeavyRainStarts, HeavyRainSaturates, exposure.Rain);
        // The keeper's existing breath pose swings negative on exhalation, ventilating the eyecup from below.
        float ventilation = atEye ? Mathf.SmoothStep(ExhaleStarts, ExhalePeaks, -breath) : 0f;
        float moisture = atEye ? Mathf.Max(cold, rain) * (1f - ExhaleMoistureDrop * ventilation) : 0f;
        float response = moisture > _condensation ? CondenseSeconds : Mathf.Lerp(ClearSeconds, ExhaleClearSeconds, ventilation);
        _condensation = Mathf.MoveToward(_condensation, moisture, delta / response);
    }

    internal void Refocus(float age = 0f)
    {
        if (_focusRemaining == 0f) _focusRemaining = Mathf.Max(0f, RefocusSeconds - age);
    }

    internal void ObserveRange(float distance)
    {
        // The gap keeps a buoy's wave motion and collision streaming from repeatedly changing focus.
        bool near = distance <= (_near == true ? RetainNearMeters : AcquireNearMeters);
        if (_near.HasValue && _near != near) Refocus();
        _near = near;
    }

    internal void ForgetRange() => _near = null;

    internal void Reset()
    {
        ForgetRange();
        _focusRemaining = _condensation = 0f;
    }
}
