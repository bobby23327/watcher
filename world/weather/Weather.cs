using Godot;
using System;
using SeaState = WatchStation.SeaState;

[Tool]
public partial class Weather : Node3D, IEnvironmentPlayback
{
    private const float SquallCloudSpeedRatio = 2.2f;
    private const float DeadCalmCloudSpeedRatio = 0.12f;
    private static readonly StringName CloudClockUniform = "cloud_clock";
    [Export(PropertyHint.Range, "0.1,40.0,0.1,suffix:s")]
    public float TransitionSeconds { get; set; } = 5.5f;
    [Export(PropertyHint.Range, "1,300,1,suffix:s")]
    public float MammatusBuildSeconds { get; set; } = 75f;
    public WeatherPreset Preset { get; private set; }
    public event Action<WeatherPreset> PresetChanged;
    public event Action<SeaState> SeaChanged;
    private float _mammatusSeconds;
    private AirConditions _mammatusEntry;
    private const float CalmAtCover = 0.8f;
    private bool _manualWind;
    private bool _manualRain;
    private bool CellRain => !_manualRain && Preset is (WeatherPreset.Thundershower or WeatherPreset.Supercell);
    private float MammatusCover => Mathf.Min(1f, _mammatusSeconds / MammatusBuildSeconds);
    [Export] public WeatherProfile FairWeather { get; set; }
    [Export] public WeatherProfile StormWeather { get; set; }
    [Export] public WeatherProfile CalmWeather { get; set; }
    public WindEffects Wind { get; private set; }
    public AirConditions Conditions { get; private set; }
    public AirConditions TargetConditions { get; private set; }
    public event Action<AirConditions> ConditionsChanged;
    public event Action<AirConditions> TargetConditionsChanged;
    internal const float RainFallSpeed = 14;
    private Tween _airTransition;
    public IslandClock Clock { get; private set; }
    private Ocean _sea;
    private MaritimeLight _air;
    private SeaCloudShadows _cloudShadows;
    public LayeredRain Rain { get; private set; }
    private Gulls _gulls;
    public SeaState CurrentWeather { get; private set; } = SeaState.BlueHour;
    private Vector2 _weatherBlend = Vector2.Zero;
    private float _weatherClock = 0.0f;
    private double _cloudClock;
    private CloudWind _cloudWind;
    private Tween _transition;
    private float _environmentRate = 1;

    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (_transition?.IsValid() == true) _transition.SetSpeedScale(value);
            if (_airTransition?.IsValid() == true) _airTransition.SetSpeedScale(value);
            GetNode<GpuParticles3D>("SuspendedRain").SpeedScale = value;
        }
    }

    public override void _Ready()
    {
        if (!float.IsFinite(MammatusBuildSeconds) || MammatusBuildSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(MammatusBuildSeconds));
        Clock = GetNode<IslandClock>("Clock");
        _sea = GetNode<Ocean>("Sea");
        _air = GetNode<MaritimeLight>("MaritimeAir");
        Rain = GetNode<LayeredRain>("Rain");
        Wind = GetNode<WindEffects>("Wind");
        _gulls = GetNode<Gulls>("Gulls");
        _cloudShadows = new SeaCloudShadows { Name = "SeaCloudShadows" };
        AddChild(_cloudShadows);
        _cloudShadows.Setup(_air.Clouds, (ShaderMaterial)_sea.MaterialOverride);
        ApplyWeather(Vector2.Zero);
        SetConditions(FairWeather.Read());
        _cloudWind = new CloudWind(Conditions);
        AdvanceCloudWind(0);
        UpdateLight(0.0f);
        if (GetParent() is not WatchStation) Clock.BindEnvironment(this);
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        SelectPreset(state.ToPreset());
        return Error.Ok;
    }

    public void SelectPreset(WeatherPreset preset)
    {
        var sea = preset.InitialSea();
        Preset = preset;
        _mammatusSeconds = 0;
        _manualWind = _manualRain = false;
        _cloudWind.Select(preset);
        _air.Clouds.SetShaderParameter("mammatus_cover", 0f);
        AdvanceCloudWind(0);
        var target = Profile(sea).Read();
        _mammatusEntry = new(Conditions.WindFromDegrees, Conditions.WindSpeed, 0);
        if (preset is WeatherPreset.Mammatus or WeatherPreset.Thundershower)
        {
            _airTransition?.Kill();
            ApplyConditions(_mammatusEntry);
            target = preset == WeatherPreset.Mammatus ? _mammatusEntry : new(target.WindFromDegrees, target.WindSpeed, 0);
        }
        TransitionAir(target);
        SetSea(sea);
        PresetChanged?.Invoke(preset);
    }

    private void SetSea(SeaState state)
    {
        bool changed = CurrentWeather != state;
        CurrentWeather = state;
        var target = state.AtmosphereBlend();
        _transition?.Kill();
        _transition = CreateWeatherTween();
        _transition.TweenMethod(Callable.From<Vector2>(ApplyWeather), _weatherBlend, target, TransitionSeconds);
        if (changed) SeaChanged?.Invoke(state);
    }

    private WeatherProfile Profile(SeaState state) => state switch
    {
        SeaState.BlueHour => FairWeather,
        SeaState.Squall => StormWeather,
        SeaState.DeadCalm => CalmWeather,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private void TransitionAir(AirConditions target)
    {
        var start = Conditions;
        _airTransition?.Kill();
        TargetConditions = target;
        TargetConditionsChanged?.Invoke(target);
        if (start == target) return;
        _airTransition = CreateWeatherTween();
        _airTransition.TweenMethod(Callable.From<float>(t => ApplyConditions(start.BlendTo(target, t))), 0f, 1f, TransitionSeconds);
    }

    private Tween CreateWeatherTween() =>
        CreateTween().SetSpeedScale(_environmentRate).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);

    public void SetConditions(AirConditions conditions)
    {
        _manualWind |= TargetConditions.WindSpeed != conditions.WindSpeed || TargetConditions.WindFromDegrees != conditions.WindFromDegrees;
        _manualRain |= TargetConditions.RainRate != conditions.RainRate;
        _airTransition?.Kill();
        TargetConditions = conditions;
        ApplyConditions(conditions);
        TargetConditionsChanged?.Invoke(conditions);
    }

    private void ApplyConditions(AirConditions conditions)
    {
        if (CellRain)
            conditions = new(conditions.WindFromDegrees, conditions.WindSpeed,
                _cloudWind.CellRainAt(GlobalPosition * 0.001f, conditions.Velocity));
        Conditions = conditions;
        var air = conditions.Velocity;
        Wind.SetWind(air);
        _sea.SetAirVelocity(air);
        _air.Clouds.SetShaderParameter("rain_slope", air / RainFallSpeed);
        Rain.SetWind(air);
        UpdateRainEmission();
        ConditionsChanged?.Invoke(conditions);
    }

    public float RainRateAt(Vector3 worldPosition) => CellRain
        ? _cloudWind.CellRainAt(worldPosition * 0.001f, Conditions.Velocity) : Conditions.RainRate;

    private void UpdateRainEmission()
    {
        var eye = GetViewport().GetCamera3D();
        if (CellRain && Preset == WeatherPreset.Thundershower && eye != null) Rain.SetLocalShower(_cloudWind, eye.GlobalPosition);
        else Rain.SetRainRate(eye != null ? RainRateAt(eye.GlobalPosition) : Conditions.RainRate);
    }

    public void SetSheltered(bool inside)
    {
        _sea.SetSheltered(inside);
        Rain.SetSheltered(inside);
        ((ShaderMaterial)GetNode<GpuParticles3D>("SuspendedRain").MaterialOverride).SetShaderParameter("sheltered", inside);
    }

    public float SampleHeight(Vector2 worldXz)
    {
        return _sea.SampleHeight(worldXz);
    }

    public override void _Process(double deltaSeconds)
    {
        double elapsed = deltaSeconds * _environmentRate;
        float delta = (float)elapsed;
        _weatherClock += delta;
        Wind.SetMotionTime(_weatherClock);
        AdvanceCloudWind(elapsed);
        UpdateCloudWeather(delta);
        UpdateLight(delta);
        if (GetViewport().GetCamera3D() is Camera3D eye)
            Rain.Follow(eye.GlobalPosition, delta);
    }

    private void UpdateCloudWeather(float delta)
    {
        if (CellRain)
            UpdateCellRain();
        if (Preset != WeatherPreset.Mammatus || delta <= 0) return;
        float previous = _mammatusSeconds;
        _mammatusSeconds += delta;
        _air.Clouds.SetShaderParameter("mammatus_cover", MammatusCover);
        if (previous < MammatusBuildSeconds && _mammatusSeconds >= MammatusBuildSeconds) SetSea(SeaState.Squall);
        var scheduled = MammatusAir();
        var wind = _manualWind ? TargetConditions : scheduled;
        var air = new AirConditions(wind.WindFromDegrees, wind.WindSpeed, _manualRain ? TargetConditions.RainRate : scheduled.RainRate);
        if (air == Conditions) return;
        TargetConditions = air;
        ApplyConditions(air);
        TargetConditionsChanged?.Invoke(air);
    }

    private AirConditions MammatusAir()
    {
        float stormSeconds = _mammatusSeconds - MammatusBuildSeconds;
        float lull = 1f - Mathf.SmoothStep(0, CalmAtCover, MammatusCover);
        var approach = new AirConditions(_mammatusEntry.WindFromDegrees, _mammatusEntry.WindSpeed * lull, 0);
        if (stormSeconds <= 0) return approach;
        var storm = StormWeather.Read();
        // Broad squalls overlap shorter gusts. Wind and rain rise together after the last gap closes.
        float gust = 1.35f + 0.23f * Mathf.Sin(Mathf.Tau * stormSeconds / 13f)
            + 0.16f * Mathf.Sin(Mathf.Tau * stormSeconds / 7.3f);
        var gale = new AirConditions(storm.WindFromDegrees, Mathf.Min(40f, storm.WindSpeed * gust), storm.RainRate);
        return approach.BlendTo(gale, Mathf.SmoothStep(0, TransitionSeconds, stormSeconds));
    }

    private void UpdateCellRain()
    {
        float rain = RainRateAt(GlobalPosition);
        UpdateRainEmission();
        if (Mathf.IsEqualApprox(rain, TargetConditions.RainRate) && Mathf.IsEqualApprox(rain, Conditions.RainRate)) return;
        TargetConditions = new(TargetConditions.WindFromDegrees, TargetConditions.WindSpeed, rain);
        Conditions = new(Conditions.WindFromDegrees, Conditions.WindSpeed, rain);
        ConditionsChanged?.Invoke(Conditions);
        TargetConditionsChanged?.Invoke(TargetConditions);
    }

    private void AdvanceCloudWind(double deltaSeconds)
    {
        // The local billow turnover rate is independent of horizontal transport.
        var speedRatio = 1.0f + (SquallCloudSpeedRatio - 1.0f) * _weatherBlend.X
            + (DeadCalmCloudSpeedRatio - 1.0f) * _weatherBlend.Y;
        _cloudClock += deltaSeconds * speedRatio;
        if (Preset == WeatherPreset.Mammatus) _air.UpdatePouches((float)_cloudClock);
        _cloudWind.Advance(Conditions, (float)deltaSeconds);
        _cloudWind.ApplyTo(_air.Clouds);
        _air.Clouds.SetShaderParameter(CloudClockUniform, (float)_cloudClock);
    }

    private void UpdateLight(float delta)
    {
        var sun = Clock.SunDirection();
        var water = (ShaderMaterial)_sea.MaterialOverride;
        _cloudShadows.Update(water, sun, _weatherBlend, (float)_cloudClock, delta, Preset == WeatherPreset.Supercell);
        _air.Illuminate(sun, _weatherBlend, _weatherClock, delta, water, MammatusCover, _cloudShadows.IslandTransmission);
        _sea.UpdateScattering(_air.Sun, _air.Environment);
    }

    private void ApplyWeather(Vector2 blend)
    {
        _weatherBlend = blend;
        _sea.SetSeaState(blend);
        _air.Clouds.SetShaderParameter("squall", blend.X);
        _air.Clouds.SetShaderParameter("anomaly", blend.Y);
        _gulls.SetDeparture(Mathf.Max(blend.X, blend.Y));
        GetNode<Horizon>("Horizon").SetVisibilityBlend(blend);
        GetNode<GpuParticles3D>("SuspendedRain").Visible = blend.Y > 0.08f;
        GetNode<GpuParticles3D>("SuspendedRain").Emitting = GetNode<GpuParticles3D>("SuspendedRain").Visible;
        ((ShaderMaterial)GetNode<GpuParticles3D>("SuspendedRain").MaterialOverride).SetShaderParameter("anomaly", blend.Y);
    }

}
