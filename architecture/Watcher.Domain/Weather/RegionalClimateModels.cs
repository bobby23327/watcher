using System;

namespace Watcher.Domain.Weather;

public readonly record struct SynopticState(
    double ClimateHours,
    float PressureHpa,
    float PressureTrendHpaPerHour,
    float Instability,
    WindReading PrevailingWind,
    float DiurnalFactor)
{
    public bool FavorsMajorStorm(float threshold) => Instability >= threshold;
}

public readonly record struct ClimateShowerCandidate(
    int WindowIndex,
    int Seed,
    double BirthPlaybackSeconds,
    double LifetimeSeconds,
    double SpawnEastMetres,
    double SpawnSouthMetres,
    float PeakRainMillimetresPerHour);

public readonly record struct NearbyShowerForecast(
    float BearingDegrees,
    float DistanceMetres,
    float PeakRainMillimetresPerHour,
    float EstimatedArrivalSeconds);

public readonly record struct RegionalClimateReading(
    SynopticState Synoptic,
    WindReading LocalWind,
    float LocalConvectiveIndex,
    float WindBlendWeight,
    float ShowerBlendWeight);

public readonly record struct RegionalClimateForecast(
    SynopticState Current,
    SynopticState Ahead,
    double LookaheadSeconds,
    WindReading LocalWind,
    WindReading AheadLocalWind,
    float LocalConvectiveIndex,
    NearbyShowerForecast? NearestShower);

public sealed class ClimateBlendState
{
    private ChannelBlend _wind;
    private ChannelBlend _shower;

    public float WindWeight => _wind.Value;
    public float ShowerWeight => _shower.Value;
    public float WindTarget => _wind.Target;
    public float ShowerTarget => _shower.Target;

    public void SetImmediate(float windWeight, float showerWeight)
    {
        ValidateUnit(windWeight, nameof(windWeight));
        ValidateUnit(showerWeight, nameof(showerWeight));
        _wind.Snap(windWeight);
        _shower.Snap(showerWeight);
    }

    public void SetTargets(float windWeight, float showerWeight, float transitionSeconds)
    {
        ValidateUnit(windWeight, nameof(windWeight));
        ValidateUnit(showerWeight, nameof(showerWeight));
        if (!float.IsFinite(transitionSeconds) || transitionSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
        _wind.SetTarget(windWeight, transitionSeconds);
        _shower.SetTarget(showerWeight, transitionSeconds);
    }

    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (seconds == 0d) return;
        _wind.Advance(seconds);
        _shower.Advance(seconds);
    }

    private static void ValidateUnit(float value, string name)
    {
        if (!float.IsFinite(value) || value is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(name);
    }

    private struct ChannelBlend
    {
        private float _from;
        private double _elapsed;
        private double _duration;

        public float Value { get; private set; }
        public float Target { get; private set; }

        public void Snap(float value)
        {
            _from = Value = Target = value;
            _elapsed = _duration = 0d;
        }

        public void SetTarget(float target, float transitionSeconds)
        {
            if (transitionSeconds <= 0f)
            {
                Snap(target);
                return;
            }
            if (MathF.Abs(Target - target) < 1e-6f) return;
            _from = Value;
            Target = target;
            _elapsed = 0d;
            _duration = transitionSeconds;
        }

        public void Advance(double seconds)
        {
            if (Value == Target) return;
            if (_duration <= 0d)
            {
                Value = Target;
                return;
            }
            _elapsed = Math.Min(_duration, _elapsed + seconds);
            float t = (float)(_elapsed / _duration);
            float smooth = t * t * (3f - 2f * t);
            Value = _elapsed >= _duration ? Target : _from + (Target - _from) * smooth;
        }
    }
}
