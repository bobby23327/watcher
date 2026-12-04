using System;

namespace Watcher.Domain.Weather;

public enum AirEvolution { Profile, EntryWindLull, GustFront }

public readonly record struct WindReading
{
    public const float MaximumSpeed = 40;
    public float FromDegrees { get; }
    public float Speed { get; }

    public WindReading(float fromDegrees, float speed)
    {
        if (!float.IsFinite(fromDegrees) || fromDegrees is < 0 or > 360)
            throw new ArgumentOutOfRangeException(nameof(fromDegrees));
        if (!float.IsFinite(speed) || speed is < 0 or > MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(speed));
        FromDegrees = fromDegrees % 360;
        Speed = speed;
    }

    internal WindReading BlendTo(WindReading target, float weight)
    {
        if (!float.IsFinite(weight) || weight is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(weight));
        if (weight == 0) return this;
        if (weight == 1) return target;
        float arc = (target.FromDegrees - FromDegrees + 540) % 360 - 180;
        float bearing = (FromDegrees + arc * weight + 360) % 360;
        return new(bearing, Speed + (target.Speed - Speed) * weight);
    }
}

public readonly record struct AirReading
{
    public WindReading Wind { get; }
    public float RainRate { get; }
    public AirReading(WindReading wind, float rainRate)
    {
        if (!float.IsFinite(rainRate) || rainRate is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(rainRate));
        Wind = wind;
        RainRate = rainRate;
    }

    public AirReading BlendTo(AirReading target, float weight)
    {
        if (weight == 0) return this;
        if (weight == 1) return target;
        return new(Wind.BlendTo(target.Wind, weight), RainRate + (target.RainRate - RainRate) * weight);
    }
}

public sealed record StageAirDefinition
{
    public AirEvolution Evolution { get; }
    public double Duration { get; }
    public bool DryBackground { get; }
    public float CalmAt { get; }
    public float GustBaseline { get; }
    public float GustAmplitude { get; }

    public StageAirDefinition(AirEvolution evolution, double duration, bool dryBackground, float calmAt,
        float gustBaseline, float gustAmplitude)
    {
        if (!Enum.IsDefined(evolution)) throw new ArgumentOutOfRangeException(nameof(evolution));
        if (!double.IsFinite(duration) || duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
        if (!(calmAt > 0 && calmAt <= 1)) throw new ArgumentOutOfRangeException(nameof(calmAt));
        if (!float.IsFinite(gustBaseline) || gustBaseline < 0) throw new ArgumentOutOfRangeException(nameof(gustBaseline));
        if (!float.IsFinite(gustAmplitude) || gustAmplitude < 0) throw new ArgumentOutOfRangeException(nameof(gustAmplitude));
        (Evolution, Duration, DryBackground, CalmAt, GustBaseline, GustAmplitude) =
            (evolution, duration, dryBackground, calmAt, gustBaseline, gustAmplitude);
    }
}

public sealed class AtmosphericPlayback
{
    private StageAirDefinition? _stage;
    private AirReading _entry, _profile;
    private WindReading? _windOverride;
    private float? _rainOverride;
    private bool _blendProfile;
    public bool OverridesWind => _windOverride.HasValue;
    public bool OverridesRain => _rainOverride.HasValue;
    public bool HasOverrides => _windOverride.HasValue || OverridesRain;
    public double Age { get; private set; }
    public AirReading Current { get; private set; }
    public AirReading Target { get; private set; }

    public void Begin(StageAirDefinition stage, AirReading profile, bool keepOverrides)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (!keepOverrides) (_windOverride, _rainOverride) = (null, null);
        _stage = stage;
        _entry = Current;
        _profile = stage.DryBackground ? new(profile.Wind, 0) : profile;
        Age = 0;
        Current = WithOverrides(_entry);
        Target = stage.Evolution == AirEvolution.Profile ? WithOverrides(_profile) : Current;
        _blendProfile = _entry != _profile;
    }

    public void SetWind(WindReading wind)
    {
        _windOverride = wind;
        UpdateOverrides();
    }

    public void SetRain(float rainRate)
    {
        _rainOverride = new AirReading(Current.Wind, rainRate).RainRate;
        UpdateOverrides();
    }

    public void SetSnapshot(AirReading value)
    {
        // Legacy full snapshots claim only the channels the caller actually changed.
        if (value.Wind != Target.Wind) _windOverride = value.Wind;
        if (value.RainRate != Target.RainRate) _rainOverride = value.RainRate;
        _blendProfile = false;
        Target = Current = value;
    }

    public AirReading WithOverrides(AirReading air) => new(_windOverride ?? air.Wind, _rainOverride ?? air.RainRate);

    private void UpdateOverrides()
    {
        Current = WithOverrides(Current);
        Target = WithOverrides(Target);
    }

    public void Advance(double seconds, float transitionSeconds, float gust)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!float.IsFinite(transitionSeconds) || transitionSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
        if (!float.IsFinite(gust)) throw new ArgumentOutOfRangeException(nameof(gust));
        if (seconds == 0 || _stage == null) return;
        Age += seconds;
        if (_stage.Evolution == AirEvolution.Profile)
        {
            if (!_blendProfile) return;
            _blendProfile = Age < transitionSeconds;
            float weight = _blendProfile ? 0.5f - 0.5f * MathF.Cos(MathF.PI * (float)(Age / transitionSeconds)) : 1;
            Current = WithOverrides(_entry.BlendTo(_profile, weight));
            return;
        }
        var evolved = _stage.Evolution == AirEvolution.EntryWindLull
            ? Lull(_stage, transitionSeconds) : GustFront(_stage, transitionSeconds, gust);
        Current = Target = WithOverrides(evolved);
    }

    private AirReading Lull(StageAirDefinition stage, float transitionSeconds)
    {
        float weight = Smooth((float)(Age / stage.Duration) / stage.CalmAt);
        float rain = stage.DryBackground ? _entry.RainRate * (1f - Smooth((float)Age / transitionSeconds)) : _entry.RainRate;
        return new(new WindReading(_entry.Wind.FromDegrees, _entry.Wind.Speed * (1 - weight)), rain);
    }

    private AirReading GustFront(StageAirDefinition stage, float transitionSeconds, float gust)
    {
        float gain = stage.GustBaseline + stage.GustAmplitude * gust;
        var speed = Math.Clamp(_profile.Wind.Speed * gain, 0, WindReading.MaximumSpeed);
        return _entry.BlendTo(new(new WindReading(_profile.Wind.FromDegrees, speed), _profile.RainRate), Smooth((float)Age / transitionSeconds));
    }

    private static float Smooth(float value)
    {
        float t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
