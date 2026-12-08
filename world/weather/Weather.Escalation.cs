using Godot;
using System;
using Watcher.Domain.Weather;

public partial class Weather
{
    private const float EscalatedSquallLightningStartWeight = 0.15f;
    private const float EscalatedSquallLightningMinScale = 0.35f;
    private const float EscalatedOffshoreRiseStepMeters = 0.005f;
    private StormEscalationProfile _escalation;
    private StormEscalationReading _escalationReading = StormEscalationReading.None;
    private float? _offshoreRiseOverride;
    internal StormEscalationProfile BaselineEscalation => _escalation;
    internal StormEscalationReading CurrentEscalation => _escalationReading;
    internal float EscalatedLightningFrequencyMultiplier =>
        _escalationReading.IsActive ? _escalationReading.LightningFrequencyMultiplier : 1f;
    internal float EscalatedBackgroundLightningWeight
    {
        get
        {
            if (!_escalationReading.IsActive || _escalation == null || _stageWeatherBlend.Y > 0.01f) return 0f;
            float wallCover = CloudWallActive ? CloudWallCoverAt(RainObserverPosition) : 0f;
            float squall = Mathf.Max(_escalationReading.MinSquallWeight, wallCover * _escalation.MaxSquallWeight);
            if (squall < EscalatedSquallLightningStartWeight || _escalation.MaxSquallWeight <= EscalatedSquallLightningStartWeight)
                return 0f;
            return Mathf.SmoothStep(EscalatedSquallLightningStartWeight, _escalation.MaxSquallWeight, squall);
        }
    }

    public void SetBaselineEscalation(StormEscalationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _escalation = profile;
        UpdateBaselineEscalation(forceRefresh: true);
    }

    public void ClearBaselineEscalation()
    {
        bool hadEscalation = _escalation != null || _escalationReading.IsActive;
        _escalation = null;
        if (hadEscalation) UpdateBaselineEscalation(forceRefresh: true);
        if (!_offshoreRiseOverride.HasValue && _sea != null && _sea.VoyageOpenWaterEnabled && _sea.OffshoreRiseMeters != 0f)
            _sea.SetOffshoreRise(0f);
    }

    internal void RefreshBaselineEscalation() => UpdateBaselineEscalation(forceRefresh: true);

    private void UpdateBaselineEscalation(bool forceRefresh = false)
    {
        var next = _escalation != null && ControlMode != WeatherControlMode.PresetPreview && Clock != null
            ? _escalation.Evaluate(Clock.PlaybackSeconds)
            : StormEscalationReading.None;
        bool changed = next != _escalationReading;
        _escalationReading = next;
        ApplyEscalatedOffshoreRise();
        if (!changed && !forceRefresh) return;
        _airVersion++;
        ApplyWeather(_stageWeatherBlend);
        if (forceRefresh && IsNodeReady())
        {
            InvalidateCloudMaps();
            RefreshAir();
        }
    }

    private void ApplyEscalatedOffshoreRise()
    {
        if (_offshoreRiseOverride.HasValue || _sea == null) return;
        if (_escalation == null || ControlMode == WeatherControlMode.PresetPreview || Clock == null) return;
        float target = Mathf.Clamp(_escalationReading.MinOffshoreRiseMeters, 0f, Ocean.MaxOffshoreRiseM);
        float current = _sea.OffshoreRiseMeters;
        bool atEndpoint = (target == 0f || target >= _escalation.PeakOffshoreRiseMeters) && current != target;
        if (atEndpoint || Mathf.Abs(current - target) >= EscalatedOffshoreRiseStepMeters)
            _sea.SetOffshoreRise(target);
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
