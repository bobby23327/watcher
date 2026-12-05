using Godot;
using System;

public partial class Ocean
{
    internal const double SemidiurnalCyclesPerDay = 2d;
    private const double TidePeriodHours = IslandClock.HoursPerDay / SemidiurnalCyclesPerDay;
    private const float SolarTideFraction = 1f / 3f;
    private const float NearshoreSwellFraction = 0.22f;
    private const double MaxPoolFrameSeconds = 0.25;
    [ExportGroup("Tides and retained water")]
    [Export] public IslandClock TideClock { get; set; }
    [Export(PropertyHint.Range, "0,3,0.01,suffix:m")] public float TidalAmplitudeMeters { get; set; } = 0.9f;
    [Export(PropertyHint.Range, "0,0.1,0.001,suffix:m/s")] public float PoolDrainRate { get; set; } = 0.01f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float SandDryRate { get; set; } = 1f / 15;
    [Export] public TidePoolDebugMode TidePoolDebugMode
    {
        get => _poolDebug;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _poolDebug = value;
            PublishDebugMode();
        }
    }

    private CoastSurveyRuntime _surveyRuntime;
    private TidePoolStateController _pools;
    private RockWaterlineField _rockWaterlines;
    private ShoreBackwashField _backwash;
    private TidePoolStateController.FixedColumn[] _backwashColumns;
    private Func<int, bool> _connectedBackwashSite;
    private Func<int, Vector2, float> _incomingSurface;
    private ShaderMaterial _poolSurface;
    internal void SetPressureSurface(Texture2D field, Vector4 window)
    {
        WaterParameters.Set(SurfaceUniform.WadingWindow, window);
        WaterParameters.Set(SurfaceUniform.WadingHeight, field);
        _poolSurface?.SetShaderParameter(SurfaceUniform.WadingWindow, window);
        _poolSurface?.SetShaderParameter(SurfaceUniform.WadingHeight, field);
    }
    private float? _tideOverride;
    private TidePoolDebugMode _poolDebug;
    private double _poolSeconds;
    private Vector2 _poolWind;
    public float TideLevel { get; private set; }
    internal float ClockTideExcursion => TidalAmplitudeMeters *
        (TideClock?.MoonMode == LunarCycleMode.Synodic ? 1f + SolarTideFraction : 1f);
    public float WaveEnvelope { get; private set; }
    internal Texture2D CoastalWindTexture => _surf.SurfaceWind;

    public void SetTideLevel(float meters)
    {
        if (!float.IsFinite(meters)) throw new ArgumentOutOfRangeException(nameof(meters));
        _tideOverride = meters;
        if (_pools != null) UpdateTide(0, seek: true);
    }

    public void ResumeClockTide()
    {
        _tideOverride = null;
        if (_pools != null) UpdateTide(0, seek: true);
    }

    private void ReadTide()
    {
        if (!float.IsFinite(TidalAmplitudeMeters) || TidalAmplitudeMeters < 0)
            throw new ArgumentOutOfRangeException(nameof(TidalAmplitudeMeters));
        TideLevel = _tideOverride ?? ClockTide(TideClock, TidalAmplitudeMeters);
        WaveEnvelope = TideLevel + _oceanFft.RmsMeters.X * NearshoreSwellFraction;
    }

    internal static double SemidiurnalTidePhase(double hour) => Math.Tau * hour / TidePeriodHours;

    internal static float ClockTide(IslandClock clock, float meanAmplitude)
    {
        double solarAngle = SemidiurnalTidePhase(clock?.Hour ?? 0d);
        float solar = (float)Math.Sin(solarAngle);
        if (clock?.MoonMode != LunarCycleMode.Synodic) return meanAmplitude * solar;
        double lunarAngle = solarAngle - SemidiurnalCyclesPerDay * clock.SynodicPhaseRadians;
        return meanAmplitude * ((float)Math.Sin(lunarAngle) + SolarTideFraction * solar);
    }

    private void InitializeTide()
    {
        _pools = new(_surveyRuntime.Pools, WaveEnvelope, PoolDrainRate, SandDryRate);
        InitializeBackwash();
        if (Survey.RockWaterlines != null)
        {
            _rockWaterlines = _surveyRuntime.RockWaterlines;
            _rockWaterlines.Bind(_water);
            _surf.BindRockWaterlines(_rockWaterlines);
        }
        BindTideMaterial(_water);
    }

    private void InitializeBackwash()
    {
        _backwash = new(TerrainSurvey);
        _backwash.Bind(_water);
        WaterParameters.Capture(SurfaceUniform.ShoreBackwash);
        WaterParameters.Capture(SurfaceUniform.ShoreBackwashGrid);
        _backwashColumns = new TidePoolStateController.FixedColumn[_backwash.SamplingSites];
        for (int i = 0; i < _backwashColumns.Length; i++)
            _backwashColumns[i] = _pools.PrepareColumn(_backwash.SamplingPosition(i));
        _connectedBackwashSite = site => !_pools.IsIsolated(_backwashColumns[site]);
        _incomingSurface = IncidentBackwashHeight;
    }

    internal void AttachPoolSurface(MeshInstance3D shelf, Mesh bed, LayeredRain rain)
    {
        _poolSurface = TidePoolSurface.Attach(shelf, bed, this, Survey.TidalBarriers, Survey.TidalGrid.Bounds);
        BindTideMaterial(_poolSurface);
        _poolSurface.SetShaderParameter(SurfaceUniform.RainMmH, _crestRainRate);
        rain.BindPrecipitationCover(_poolSurface);
    }

    private void BindTideMaterial(ShaderMaterial material)
    {
        _pools.BindMaps(material);
        PublishLevels(material);
        material.SetShaderParameter(SurfaceUniform.TidePoolDebugMode, (int)_poolDebug);
        material.SetShaderParameter(SurfaceUniform.PoolWind, _poolWind);
        material.SetShaderParameter(SurfaceUniform.PoolSeconds, (float)_poolSeconds);
    }

    private void PublishLevels(ShaderMaterial material)
    {
        var parameters = OceanShaderParameters.For(material);
        parameters.Set(SurfaceUniform.TideLevel, TideLevel);
        parameters.Set(SurfaceUniform.WaveEnvelope, WaveEnvelope);
    }

    private void PublishDebugMode()
    {
        WaterParameters?.Set(SurfaceUniform.TidePoolDebugMode, (int)_poolDebug);
        _shelf?.SetShaderParameter(SurfaceUniform.TidePoolDebugMode, (int)_poolDebug);
        _poolSurface?.SetShaderParameter(SurfaceUniform.TidePoolDebugMode, (int)_poolDebug);
    }

    private void UpdateTide(double realSeconds, bool seek = false)
    {
        if (seek)
        {
            _shoreQueryVersion++;
            _backwash.Reset();
        }
        float seconds = (float)Math.Min(realSeconds, MaxPoolFrameSeconds) * EnvironmentRate;
        if (seek)
        {
            ReadTide();
            UpdateVoyageObstacleWater();
        }
        _pools.Advance(seconds, WaveEnvelope, seek);
        _poolSeconds += seconds;
        PublishLevels(_water);
        if (_shelf != null) PublishLevels(_shelf);
        if (_poolSurface != null)
        {
            PublishLevels(_poolSurface);
            _poolSurface.SetShaderParameter(SurfaceUniform.PoolSeconds, (float)_poolSeconds);
        }
    }

    private void SetPoolWind(Vector2 velocity)
    {
        _poolWind = velocity;
        _poolSurface?.SetShaderParameter(SurfaceUniform.PoolWind, velocity);
        _shelf?.SetShaderParameter(SurfaceUniform.PoolWind, velocity);
    }

    private void UpdateBackwash()
    {
        _backwash.Advance(WaveClock, _weatherBlend.Y < 1f, _connectedBackwashSite, _incomingSurface);
        WaterParameters.Set(SurfaceUniform.ShoreBackwashBlend, _backwash.Blend);
        _shelf?.SetShaderParameter(SurfaceUniform.ShoreBackwashBlend, _backwash.Blend);
    }

    private float IncidentBackwashHeight(int site, Vector2 point)
    {
        // Match the Eulerian shoreline probe. The reservoir only receives water carried in by the incident wave.
        float attenuation = _pools.Attenuation(_backwashColumns[site]);
        var orbit = SimulationDisplacement(point, ShoreBackwashField.SpacingM, attenuation);
        if (_choppiness > 0f || HillSurfaceActive)
        {
            var source = point - Xz(orbit);
            if (source != point)
            {
                attenuation = _pools.Attenuation(source);
                orbit = SimulationDisplacement(source, ShoreBackwashField.SpacingM, attenuation);
            }
        }
        return IncidentParcelHeight(point, orbit.Y, attenuation);
    }

    private float ParcelMeanHeight(Vector2 position, float attenuation) => Mathf.Lerp(WaveEnvelope, MeanLocalHeight(position), attenuation);

    private float IncidentParcelHeight(Vector2 position, float fftHeight, float attenuation) =>
        ParcelMeanHeight(position, attenuation) + fftHeight + LocalParcelWave(position, attenuation);

    private float LocalParcelWave(Vector2 position, float attenuation)
    {
        float localWave = HillMacroOnly ? 0f : attenuation * _localWaves.HeightAt(position);
        if (localWave != 0f) localWave *= VoyageWaveTransmissionAt(position);
        return localWave;
    }

    private float AttenuatedParcelHeight(Vector2 position, float fftHeight, float attenuation)
    {
        float level = _backwash.ResolveHeight(position, IncidentParcelHeight(position, fftHeight, attenuation));
        return level + (_rockWaterlines?.Climb(position, level, WaveClock, attenuation * (1 - _weatherBlend.Y)) ?? 0);
    }
}
