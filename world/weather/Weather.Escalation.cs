using Godot;
using System;
using Watcher.Domain.Weather;

public partial class Weather
{
    private StormEscalationProfile _escalation;
    private StormEscalationReading _escalationReading = StormEscalationReading.None;
    internal StormEscalationProfile BaselineEscalation => _escalation;
    internal StormEscalationReading CurrentEscalation => _escalationReading;

    public void SetBaselineEscalation(StormEscalationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _escalation = profile;
        UpdateBaselineEscalation(forceRefresh: true);
    }

    public void ClearBaselineEscalation()
    {
        if (_escalation == null && !_escalationReading.IsActive) return;
        _escalation = null;
        UpdateBaselineEscalation(forceRefresh: true);
    }

    private void UpdateBaselineEscalation(bool forceRefresh = false)
    {
        var next = _escalation != null && ControlMode != WeatherControlMode.PresetPreview && Clock != null
            ? _escalation.Evaluate(Clock.PlaybackSeconds)
            : StormEscalationReading.None;
        bool changed = next != _escalationReading;
        _escalationReading = next;
        if (!changed && !forceRefresh) return;
        _airVersion++;
        ApplyWeather(_stageWeatherBlend);
        if (forceRefresh && IsNodeReady())
        {
            InvalidateCloudMaps();
            RefreshAir();
        }
    }

    private AirReading EscalateAir(AirReading baseline) =>
        _escalationReading.IsActive
            ? _escalationReading.Apply(baseline, _atmosphere.OverridesWind, _atmosphere.OverridesRain)
            : baseline;

    private WindReading EscalateWind(WindReading baseline) =>
        _escalationReading.IsActive
            ? _escalationReading.ApplyWind(baseline, _atmosphere.OverridesWind)
            : baseline;

    private float EscalateRain(float baselineRainRate) =>
        _escalationReading.IsActive
            ? _escalationReading.ApplyRain(baselineRainRate, _atmosphere.OverridesRain)
            : baselineRainRate;

    private Vector2 EffectiveWeatherBlend(Vector2 stageBlend)
    {
        if (!_escalationReading.IsActive || stageBlend.Y > 0.01f) return stageBlend;
        return new(Mathf.Max(stageBlend.X, _escalationReading.MinSquallWeight), stageBlend.Y);
    }
}
