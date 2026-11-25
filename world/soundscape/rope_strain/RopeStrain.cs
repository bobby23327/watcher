using Godot;
using System;

public partial class RopeStrain : Node3D, IEnvironmentPlayback, IWindReceiver
{
    private const float MinTimberSpeed = 0.095f;
    private const float FullTimberSpeed = 0.9f;
    private const float TimberOnsetSeconds = 0.05f;
    private const float MinGustSpeed = 0.055f;
    private const float FullGustSpeed = 0.55f;
    private const float LoadedRopeChance = 0.28f;
    private static readonly Vector2 TimberGainDb = new(-9f, 2.4f);
    private static readonly Vector2 GustGainDb = new(-6f, -0.8f);
    private static readonly Vector2 WindStartDelay = new(2.1f, 4.6f);
    private static readonly Vector2 FairWindInterval = new(8.5f, 19f);
    private static readonly Vector2 StormWindInterval = new(3.8f, 10.5f);
    private static readonly Vector2 WindStrainSection = new(0.2f, 0.84f);
    private static readonly Vector2 ImpactPitch = new(0.86f, 1.04f);
    private readonly RandomNumberGenerator _random = new();
    private CoastalRopeBridge _bridge;
    private StrainVoice _timber;
    private StrainVoice _hemp;
    private float _windSpeed = AirConditions.FairSpeed;
    private float _onsetRemaining;
    private (Vector3 Position, float Speed) _timberOnset;
    private float _untilGust;
    private float _environmentRate = 1f;
    private bool _gustVoice;

    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (_gustVoice) _hemp.StreamPaused = value == 0f;
        }
    }

    public override void _Ready()
    {
        _timber = GetNode<StrainVoice>("Timber");
        _hemp = GetNode<StrainVoice>("Hemp");
        var host = GetParent();
        if (host is Window)
        {
            SetPhysicsProcess(false);
            return;
        }
        _bridge = host as CoastalRopeBridge ?? throw new InvalidOperationException("Rope strain requires a coastal bridge.");
        _untilGust = InRange(WindStartDelay);
        SetPhysicsProcess(DisplayServer.GetName() != "headless");
    }

    public Error SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state)) return Error.InvalidParameter;
        SetWind(state.DefaultWind());
        return Error.Ok;
    }

    public void SetWind(HorizontalWind wind)
    {
        if (_windSpeed == 0f && wind.Speed > 0f) _untilGust = InRange(WindStartDelay);
        _windSpeed = wind.Speed;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_timber.Playing) TrackTimberOnset((float)delta);
        float windSeconds = (float)delta * _environmentRate;
        if (windSeconds > 0f && _windSpeed > 0f) AdvanceGust(windSeconds);
    }

    private void TrackTimberOnset(float delta)
    {
        var strain = _bridge.SampleStrain();
        if (_onsetRemaining == 0f)
        {
            if (strain.Speed < MinTimberSpeed) return;
            _onsetRemaining = TimberOnsetSeconds;
            _timberOnset = strain;
        }
        if (strain.Speed > _timberOnset.Speed) _timberOnset = strain;
        _onsetRemaining = Mathf.Max(_onsetRemaining - delta, 0f);
        if (_onsetRemaining == 0f) ReleaseTimber(_timberOnset.Position, _timberOnset.Speed);
    }

    private void ReleaseTimber(Vector3 point, float speed)
    {
        float pressure = Mathf.SmoothStep(MinTimberSpeed, FullTimberSpeed, speed);
        float gain = Mathf.Lerp(TimberGainDb.X, TimberGainDb.Y, pressure);
        float pitch = Mathf.Lerp(ImpactPitch.Y, ImpactPitch.X, pressure);
        _timber.ReleaseAt(point, gain, pitch);
        if (_random.Randf() < LoadedRopeChance * pressure)
            PlayHemp(point, gain, pitch, false);
    }

    private void AdvanceGust(float elapsed)
    {
        _untilGust -= elapsed;
        float speed = _bridge.WindSwaySpeed;
        if (_untilGust > 0f || speed < MinGustSpeed) return;
        float gale = Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, _windSpeed);
        _untilGust = InRange(FairWindInterval.Lerp(StormWindInterval, gale));
        float pressure = Mathf.SmoothStep(MinGustSpeed, FullGustSpeed, speed);
        var point = _bridge.SampleDeckPosition(InRange(WindStrainSection));
        PlayHemp(point, Mathf.Lerp(GustGainDb.X, GustGainDb.Y, pressure),
            Mathf.Lerp(ImpactPitch.Y, ImpactPitch.X, pressure), true);
    }

    private void PlayHemp(Vector3 point, float gain, float pitch, bool gust)
    {
        if (_hemp.Playing) return;
        _gustVoice = gust;
        _hemp.StreamPaused = false;
        _hemp.ReleaseAt(point, gain, pitch);
    }

    private float InRange(Vector2 bounds) => _random.RandfRange(bounds.X, bounds.Y);
}
