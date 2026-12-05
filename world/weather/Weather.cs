using Godot;
using System;
using Watcher.Domain.Weather;
using SeaState = WatchStation.SeaState;

[Tool]
public partial class Weather : Node3D, IEnvironmentPlayback, ISerializationListener
{
    private const float SquallCloudSpeedRatio = 2.2f;
    private const float DeadCalmCloudSpeedRatio = 0.12f;
    private static readonly StringName CloudClockUniform = "cloud_clock";
    [Export(PropertyHint.Range, "0.1,40.0,0.1,suffix:s")]
    public float TransitionSeconds
    {
        get => _transitionSeconds;
        set => _transitionSeconds = PositiveSeconds(value, nameof(TransitionSeconds));
    }
    private float _transitionSeconds = 5.5f;
    [Export(PropertyHint.Range, "1,300,1,suffix:s")]
    public float MammatusBuildSeconds
    {
        get => _mammatusBuildSeconds;
        set => _mammatusBuildSeconds = PositiveSeconds(value, nameof(MammatusBuildSeconds));
    }
    internal const float DefaultCloudFormationSeconds = 75f;
    private float _mammatusBuildSeconds = DefaultCloudFormationSeconds;

    private static float PositiveSeconds(float value, string name) => float.IsFinite(value) && value > 0
        ? value : throw new ArgumentOutOfRangeException(name);
    public WeatherPreset Preset { get; private set; }
    public event Action<WeatherPreset> PresetChanged;
    /// <summary>One event per discharge, with its world-space acoustic origin in metres and a station-local serial.</summary>
    public event Action<Vector3, int> LightningDischarged;
    public event Action<SeaState> SeaChanged;
    private readonly AtmosphericPlayback _atmosphere = new();
    private CloudWind ActiveCell => _stormEvents.Count > 0 ? _stormEvents[0].Cloud : _cloudWind;
    private bool CellRain => !_atmosphere.OverridesRain && HasConvectiveCells;
    [Export] public WeatherProfile FairWeather { get; set; }
    [Export] public WeatherProfile StormWeather { get; set; }
    [Export] public WeatherProfile CalmWeather { get; set; }
    [ExportGroup("Daylight Rendering")]
    [Export] public SeaSkyReflection.ReflectionQuality SkyReflectionQuality { get; set; } =
        SeaSkyReflection.ReflectionQuality.Immediate;
    [Export] public SeaCloudShadows.SolarCarrierMode SolarCarrier { get; set; } =
        SeaCloudShadows.SolarCarrierMode.IslandSample;
    [Export(PropertyHint.Range, "0,1,0.01")] public float DirectionalSkyBlend { get; set; }
    public WindEffects Wind { get; private set; }
    public AirConditions Conditions { get; private set; }
    public AirConditions TargetConditions { get; private set; }
    public event Action<AirConditions> ConditionsChanged;
    public event Action<AirConditions> TargetConditionsChanged;
    internal const float RainFallSpeed = 14;
    private AirConditions BackgroundAir => new(_atmosphere.Current);
    private double _seaElapsed;
    private Vector2 _seaStart, _seaDestination;
    private bool _blendingSea;
    private Vector2? _dropWind, _seaWind, _columnWind;
    private AirConditions RegionalAir => _influences.SampleGlobal(SynopticBackgroundAir());
    private Vector3 RainObserverPosition => GetViewport().GetCamera3D()?.GlobalPosition ?? GlobalPosition;
    public IslandClock Clock { get; private set; }
    private Ocean _sea;
    internal Ocean Sea => _sea;
    internal void BindOffshoreBeacon(LighthouseBeacon beacon, Func<float, OffshoreBeam> capture = null) =>
        _air.BindOffshoreBeacon(beacon, _sea, Rain, capture);
    internal void BindOffshoreSignal(Func<float, OffshoreBeam> capture) => _air.BindOffshoreSignal(capture, _sea, Rain);
    internal void BindOffshorePaint(OilPaintEffect paint) => _air.BindPainterlyFinish(paint);
    internal Gulls Birds => _gulls;
    public float OffshoreRiseMeters => _sea.OffshoreRiseMeters;
    public void SetOffshoreRise(float meters) => _sea.SetOffshoreRise(meters);
    private MaritimeLight _air;
    internal MaritimeLight Atmosphere => _air;
    private SeaCloudShadows _cloudShadows;
    private SeaSkyReflection _skyReflection;
    internal bool DeferStartupSkyCapture { get; set; }
    internal bool HasSkyReflection => _skyReflection.HasPublished;
    private SkyDiffuseIrradiance _directionalSky;
    private ulong _daylightRevision;
    public LayeredRain Rain { get; private set; }
    private Gulls _gulls;
    public SeaState CurrentWeather { get; private set; } = SeaState.BlueHour;
    private Vector2 _weatherBlend = Vector2.Zero;
    private float _weatherClock = 0.0f;
    private double _cloudClock;
    private CloudWind _cloudWind;
    private CloudWind _backgroundWind;
    private (Vector2 DriftKm, Vector2 CellAxis) _publishedCloudWind;
    private StormDischarges _lightning;
    internal StormDischarges Discharges => _announcedDischarge ?? _visibleDischarge ?? _lightning;
    private float _environmentRate = 1;

    public float EnvironmentRate
    {
        set
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(EnvironmentRate));
            _environmentRate = value;
            GetNode<GpuParticles3D>("SuspendedRain").SpeedScale = value;
        }
    }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(FairWeather);
        ArgumentNullException.ThrowIfNull(StormWeather);
        ArgumentNullException.ThrowIfNull(CalmWeather);
        BindWeatherNodes();
        BindCloudMaps();
        ApplyWeather(Vector2.Zero);
        _cloudWind = new CloudWind(FairWeather.Read());
        _backgroundWind = new CloudWind(FairWeather.Read());
        SetConditions(FairWeather.Read());
        InitializeDirector();
        _daylightRevision = Clock.DaylightRevision;
        UpdateLight(Clock.Daylight, 0f, RainRateAt(RainObserverPosition));
        if (GetParent() is not WatchStation) Clock.BindEnvironment(this);
    }

    void ISerializationListener.OnBeforeSerialize() { }

    // Assembly reload replaces the script instance without rebuilding the scene's weather director.
    void ISerializationListener.OnAfterDeserialize() => SetProcess(false);

    private void BindWeatherNodes()
    {
        Clock = GetNode<IslandClock>("Clock");
        _sea = GetNode<Ocean>("Sea");
        _sea.GetNode<Surf>("Surf").BindAtmosphere(SampleAt);
        _lightning = CreateDischarges();
        _wallDischarges = CreateDischarges();
        _air = GetNode<MaritimeLight>("MaritimeAir");
        Rain = GetNode<LayeredRain>("Rain");
        Wind = GetNode<WindEffects>("Wind");
        Wind.BindOceanSurface(_sea);
        _gulls = GetNode<Gulls>("Gulls");
    }

    private void BindCloudMaps()
    {
        var water = (ShaderMaterial)_sea.MaterialOverride;
        _cloudShadows = new SeaCloudShadows { Name = "SeaCloudShadows", SolarCarrier = SolarCarrier };
        AddChild(_cloudShadows);
        _cloudShadows.Setup(_air.Clouds, water);
        _air.BindCloudShadows(_cloudShadows);
        _skyReflection = new SeaSkyReflection { Name = "SeaSkyReflection", Quality = SkyReflectionQuality };
        AddChild(_skyReflection);
        _skyReflection.Bind(_air.Clouds, water);
        _air.BindDaylightWater(water);
        BindDirectionalSky();
    }

    private void BindDirectionalSky()
    {
        if (!float.IsFinite(DirectionalSkyBlend) || DirectionalSkyBlend is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(DirectionalSkyBlend));
        if (DirectionalSkyBlend == 0f || RenderingServer.GetRenderingDevice() == null) return;
        _directionalSky = new SkyDiffuseIrradiance { Name = "SkyDiffuseIrradiance" };
        AddChild(_directionalSky);
        _directionalSky.Bind(_air.Clouds, GlobalPosition);
        _directionalSky.Changed += ApplyDirectionalSky;
    }

    private void ApplyDirectionalSky(SkyDiffuseCoefficients sky) => ApplyDirectionalSky(sky, DirectionalSkyBlend);

    private void ApplyDirectionalSky(SkyDiffuseCoefficients sky, float strength)
    {
        var water = (ShaderMaterial)_sea.MaterialOverride;
        sky.Apply(water);
        water.SetShaderParameter("sky_diffuse_strength", strength);
        _cloudShadows.ApplySkyDiffuse(sky.Mean, sky.East, sky.Up, sky.South, strength);
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        SelectPreset(state.ToPreset());
        return Error.Ok;
    }

    public void SelectPreset(WeatherPreset preset) => ReplayPreview(preset);

    public void ReplayPreview(WeatherPreset preset)
    {
        if (!_previews.TryGetValue(preset, out var program)) throw new ArgumentOutOfRangeException(nameof(preset));
        ChangeProgram(() => _director.Preview(program));
    }

    private void SetSea(SeaState state)
    {
        CurrentWeather = state;
        var target = state.AtmosphereBlend();
        _seaStart = _weatherBlend;
        _seaDestination = target;
        _seaElapsed = 0;
        _blendingSea = _seaStart != target;
    }

    private WeatherProfile Profile(SeaState state) => state switch
    {
        SeaState.BlueHour => FairWeather,
        SeaState.Squall => StormWeather,
        SeaState.DeadCalm => CalmWeather,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private void SetAirTarget(AirConditions target)
    {
        if (TargetConditions == target) return;
        TargetConditions = target;
        if (!_installingStage) TargetConditionsChanged?.Invoke(target);
    }

    private float Ease(double seconds) =>
        0.5f - 0.5f * Mathf.Cos(Mathf.Pi * (float)Math.Min(1, seconds / TransitionSeconds));

    private void AdvanceTransitions(double seconds)
    {
        if (_blendingSea)
        {
            _seaElapsed += seconds;
            _blendingSea = _seaElapsed < TransitionSeconds;
            ApplyWeather(_blendingSea ? _seaStart.Lerp(_seaDestination, Ease(_seaElapsed)) : _seaDestination);
        }
    }

    public void SetWindOverride(float fromDegrees, float speed)
    {
        _atmosphere.SetWind(new WindReading(fromDegrees, speed));
        PublishAir();
    }

    public void SetRainOverride(float rainRate)
    {
        _atmosphere.SetRain(rainRate);
        PublishAir();
    }

    public void SetConditions(AirConditions conditions)
    {
        _atmosphere.SetSnapshot(conditions.Reading);
        PublishAir();
    }

    private void PublishAir()
    {
        SetAirTarget(new(_atmosphere.Target));
        if (UsesRainField) InvalidateCloudMaps();
        RefreshAir();
    }

    private float RefreshAir(float rainElapsed = 0f)
    {
        PublishRainField(rainElapsed);
        var measured = SampleAt(GlobalPosition);
        if (measured != Conditions)
        {
            Conditions = measured;
            if (!_installingStage) ConditionsChanged?.Invoke(measured);
        }
        var regional = RegionalAir;
        // The sea envelope already provides inertia when a restored preview reinstalls its air target.
        _sea.SetRegionalSeaWeather(_influences.SampleGlobal(SynopticTargetAir()));
        if (_columnWind != regional.Velocity)
        {
            _air.Clouds.SetShaderParameter("rain_slope", regional.Velocity / RainFallSpeed);
            if (_environmentRate == 0 && _columnWind.HasValue) InvalidateCloudMaps();
            _columnWind = regional.Velocity;
        }
        var observer = RainObserverPosition;
        var local = SampleAt(observer);
        RefreshSeaWind(regional, observer, local, rainElapsed);
        UpdateRainEmission(observer, local);
        return local.RainRate;
    }

    public AirConditions SampleAt(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        if (CurrentRainField is { } field) return SampleAirWithRainField(worldPosition, field);
        var baseline = _atmosphere.Current;
        var climate = BlendRegionalClimateWind(baseline.Wind, worldPosition);
        var wind = ApplyConvectiveWind(new HorizontalWind(climate.FromDegrees, climate.Speed), worldPosition);
        float rain = CellRain
            ? Mathf.Max(baseline.RainRate, ConvectiveRainAt(worldPosition * WeatherKilometresPerMetre, RegionalAir.Velocity))
            : baseline.RainRate;
        return _influences.Sample(ApplyCloudWallAir(new(wind.FromDegrees, wind.Speed, rain), worldPosition), worldPosition);
    }

    public float RainRateAt(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        return CurrentRainField is { } field ? field.RateAt(worldPosition) : SampleAt(worldPosition).RainRate;
    }

    internal float GustAt(Vector3 worldPosition) => GustAt(SampleAt(worldPosition).Wind, worldPosition);

    internal float GustAt(HorizontalWind wind, Vector3 worldPosition) =>
        wind.GustAt(ToWeatherChartPoint(worldPosition), _weatherClock);

    private void UpdateRainEmission(Vector3 position, AirConditions local)
    {
        _sea.SetCrestWeather(local, CloudWallCoverAt(position));
        Wind.SampleWind(this, position, local.Velocity);
        if (_dropWind != local.Velocity)
        {
            Rain.SetWind(local.Velocity);
            _dropWind = local.Velocity;
        }
        if (UsesRainField) UpdateFieldRainEmission(position, local.RainRate);
        else UpdateLegacyRainEmission(position, local.RainRate);
    }

    private void UpdateLegacyRainEmission(Vector3 position, float localRate)
    {
        CloudWind near = CellRain ? ShowerAt(position * WeatherKilometresPerMetre, localRate) : null;
        if (near != null) ApplyLocalShowers(near, position, localRate);
        else Rain.SetRainRate(localRate);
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
        if (elapsed > 0) _director.Advance(elapsed, _advanceSlice);
        else AdvanceSlice(elapsed);
        RestoreClimateShowersIfPending();
        float rainRate = RefreshAir(delta);
        var daylight = Clock.Daylight;
        RefreshDaylightCaches();
        UpdateLight(daylight, delta, rainRate, (float)deltaSeconds);
        if (_directionalSky != null && !DeferStartupSkyCapture)
        {
            _directionalSky.SetAnchor(GlobalPosition);
            _directionalSky.Update((float)deltaSeconds);
        }
        if (GetViewport().GetCamera3D() is Camera3D eye)
            PresentObserver(eye, daylight, delta, (float)deltaSeconds);
    }

    private void PresentObserver(Camera3D eye, DaylightSample daylight, float delta, float frameSeconds)
    {
        var position = eye.GetCameraTransform().Origin;
        UpdateCloudWallMistView(position);
        if (!DeferStartupSkyCapture)
            _skyReflection.Update(position, daylight.SunDirection, Preset, (float)_cloudClock, frameSeconds,
                Aurora.IsVisible ? Aurora.ClockSeconds : 0f);
        Rain.Follow(eye.GlobalPosition, delta);
    }

    private void AdvanceAirEnvelope(double seconds)
    {
        bool gusty = _activeStage?.AirProgram.Evolution == AirEvolution.GustFront;
        float gust = gusty ? _stageAir.Wind.GustAt(ToWeatherChartPoint(GlobalPosition), (float)(_atmosphere.Age + seconds)) : 0;
        _atmosphere.Advance(seconds, TransitionSeconds, gust);
        SetAirTarget(new(_atmosphere.Target));
    }

    private void AdvanceSlice(double seconds) =>
        RunTransaction(seconds, static (weather, elapsed) => weather.AdvanceEnvironment(elapsed));

    private void AdvanceEnvironment(double seconds)
    {
        if (seconds == 0 || (_stormEvents.Count == 0 && !_stageCellPending))
        {
            AdvanceAtmosphere(seconds);
            return;
        }
        while (seconds > 0)
        {
            double step = _stageCellPending ? Math.Min(seconds, _cloudWind.RemainingSeconds) : seconds;
            foreach (var storm in _stormEvents) step = Math.Min(step, storm.Remaining);
            foreach (var storm in _stormEvents) storm.Remaining -= step;
            AdvanceAtmosphere(step);
            seconds -= step;
            if (_stageCellPending && _cloudWind.RemainingSeconds <= 0d) InstallStageCell(seconds);
            ExpireEventCells();
        }
    }

    private void AdvanceAtmosphere(double seconds)
    {
        float delta = (float)seconds;
        _weatherClock += delta;
        Wind.SetMotionTime(_weatherClock);
        AdvanceTransitions(seconds);
        AdvanceAirEnvelope(seconds);
        _influences.Advance(seconds);
        AdvanceCloudWall(seconds);
        AdvanceClimateBlend(seconds);
        AdvanceCloudWind(seconds);
        AdvanceAurora(seconds);
        UpdateLightning(delta, _environmentRate > 0 ? delta / _environmentRate : 0);
        AdvanceClimateShowerSchedule(seconds);
        AdvanceClimateSwell(seconds);
    }

    private void AdvanceCloudWind(double deltaSeconds)
    {
        // The local billow turnover rate is independent of horizontal transport.
        var speedRatio = 1.0f + (SquallCloudSpeedRatio - 1.0f) * _weatherBlend.X
            + (DeadCalmCloudSpeedRatio - 1.0f) * _weatherBlend.Y;
        _cloudClock += deltaSeconds * speedRatio;
        var steering = HasProcess ? _influences.SampleGlobal(new(_atmosphere.WithOverrides(_stageAir.Reading))) : RegionalAir;
        _backgroundWind.Advance(RegionalAir, (float)deltaSeconds);
        AdvanceConvectiveWinds(steering, (float)deltaSeconds);
        UpdateCoverage((float)deltaSeconds);
        if (_coverage.Active) _air.UpdatePouches((float)_cloudClock);
        PublishCloudWind();
        _air.Clouds.SetShaderParameter(CloudClockUniform, (float)_cloudClock);
    }

    private void PublishCloudWind()
    {
        PublishStormNeighbors();
        _backgroundWind.ApplyDrift(_air.Clouds);
        ActiveCell.ApplyCell(_air.Clouds);
        _publishedCloudWind = (_backgroundWind.LowDriftKm, ActiveCell.CellAxis);
    }

    internal void BindSunlight(WatchStation station) => _cloudShadows.BindIsland(station);

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        Rain.BindVoyageCoasts(coasts);
        _cloudShadows.BindVoyageCoasts(coasts);
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        _cloudShadows.UnbindVoyageCoasts(coasts);
        Rain.UnbindVoyageCoasts(coasts);
    }

    internal Compositor WithClouds(Compositor previous) => _air.WithClouds(previous);

    private void RefreshDaylightCaches()
    {
        if (_daylightRevision == Clock.DaylightRevision) return;
        _daylightRevision = Clock.DaylightRevision;
        InvalidateCloudMaps();
        if (_directionalSky == null) return;
        _directionalSky.Invalidate();
        ApplyDirectionalSky(default, 0f);
    }

    private void UpdateLight(DaylightSample daylight, float delta, float rainRate, float realDelta = 0f)
    {
        var sun = daylight.SunDirection;
        var moon = daylight.Moon;
        var water = (ShaderMaterial)_sea.MaterialOverride;
        var island = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        var observer = RainObserverPosition;
        var farObserver = new Vector2(observer.X, observer.Z);
        float bgRain = Mathf.Clamp(RegionalAir.RainRate / 40f, 0f, 1f);
        bool hasRainSources = bgRain > 0.001f || HasConvectiveCells || CloudWallActive || _weatherBlend.X > 0.15f;
        _cloudShadows.Update(water, sun, _weatherBlend, (float)_cloudClock, delta, realDelta, island, farObserver,
            HasSupercell(), moon.Direction, bgRain, hasRainSources);
        float overcast = _coverage.OvercastAt(island, _publishedCloudWind.DriftKm, _publishedCloudWind.CellAxis);
        float pathGain = SolarCarrier == SeaCloudShadows.SolarCarrierMode.Unoccluded && sun.Y > 0f
            ? 1f - Mathf.Clamp(overcast, 0f, 1f) : _cloudShadows.IslandGain;
        ApplyCloudWallLighting(sun, moon.Direction);
        PublishAurora(sun, water);
        Rain.SetSolarRainLighting(_cloudShadows, sun, UsesRainSolar && _cloudShadows.CanCapture);
        _air.Illuminate(sun, moon, _weatherBlend, overcast, pathGain, _cloudShadows.SolarCarrierGain, rainRate);
        if (_sea.VoyageOpenWaterEnabled)
            _air.PublishVoyageVisibility(water, (_sea.GlobalPosition.Y + _sea.TideLevel) * WeatherKilometresPerMetre, _weatherBlend.X);
        _sea.UpdateScattering(_air.Sun, _air.Environment, _air.Moon);
    }

    private void ApplyWeather(Vector2 blend)
    {
        _weatherBlend = blend;
        _sea.SetSeaState(blend);
        _air.Clouds.SetShaderParameter("squall", blend.X);
        _air.Clouds.SetShaderParameter("anomaly", blend.Y);
        _gulls.SetDeparture(blend);
        GetNode<Horizon>("Horizon").SetVisibilityBlend(blend);
        GetNode<GpuParticles3D>("SuspendedRain").Visible = blend.Y > 0.08f;
        GetNode<GpuParticles3D>("SuspendedRain").Emitting = GetNode<GpuParticles3D>("SuspendedRain").Visible;
        ((ShaderMaterial)GetNode<GpuParticles3D>("SuspendedRain").MaterialOverride).SetShaderParameter("anomaly", blend.Y);
    }

}
