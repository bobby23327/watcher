using Godot;
using System;
using Watcher.Domain.Coast;

[Tool]
public partial class Ocean : MeshInstance3D, IEnvironmentPlayback, IDriftSea, IShoreWaterField
{
    public const int MaxInverseSteps = 12;
    public const int FixedPointSteps = 3;
    public const float OrbitDifferenceM = 0.025f;
    public const float MinResolvableJacobian = 0.18f;
    public const float MaxNewtonStepM = 6.0f;
    public const float WaterlinePrecisionM = 0.00028f;
    public const float GridHalfIntervals = (OceanSurfaceGrid.CoastSubdivisions + 1) * 0.5f;
    private OceanSurfaceGrid _grid;
    internal float UniformGridRadius => _grid.CoreRadius;
    public const float CalmClockRate = 0.1f;
    public const float MaxOffshoreRiseM = 60f;
    private static class SurfaceUniform
    {
        internal static readonly StringName WaveClock = "wave_clock";
        internal static readonly StringName WaveScale = "wave_scale";
        internal static readonly StringName ShoreHeading = "shore_wave_heading";
        internal static readonly StringName OceanWind = "ocean_wind";
        internal static readonly StringName FoamDrift = "foam_drift_heading";
        internal static readonly StringName WindSpeed = "sea_wind_speed_mps";
        internal static readonly StringName ParticleWind = "air_velocity";
        internal static readonly StringName RippleHeadings = "ripple_headings";
        internal static readonly StringName RippleBlend = "ripple_blend";
        internal static readonly StringName RippleGain = "ripple_gain";
        internal static readonly StringName SwashActivity = "swash_activity";
        internal static readonly StringName ShelfCaustics = "caustic_strength";
        internal static readonly StringName SkyFill = "sea_sky_fill";
        internal static readonly StringName ShelfSky = "shelf_sky_irradiance";
        internal static readonly StringName SpraySky = "spray_sky_fill";
        internal static readonly StringName DirectionToSun = "sea_scatter_to_sun";
        internal static readonly StringName SunIrradiance = "sea_scatter_irradiance";
    }

    public float OffshoreRiseMeters { get; private set; } = 18f;
    [Export] public CoastSurveyDefinition Survey { get; set; }
    private ShoalCirculation _current;
    private Node3D _barrierStation;
    private CoastFrame _frame;
    private Transform3D _pose;
    private ulong _shoreQueryVersion;
    private ulong _seenFftVersion, _seenParticleVersion;
    private float _environmentRate = 1;
    private Vector2? _worldWind;
    private OffshoreSwellState? _worldSwell;
    [ExportGroup("Sea state")]
    [Export] public SeaWaveProfile WaveProfile { get; set; }
    [Export(PropertyHint.Range, "1.0,3.2,0.05")]
    public float StormWaveScale { get; set; } = 2.75f;
    [Export(PropertyHint.Range, "0.0,0.08,0.001")]
    public float DeadCalmWaveScale { get; set; } = 0.009f;
    private ShaderMaterial _water;
    private ShaderMaterial _shelf;
    private Surf _surf;
    private CrestFronts _fronts;
    private FoamTransport _foam;
    private Spindrift _spindrift;
    private float _crestRainRate;
    private SeaReflectionOccluders _reflectionOccluders;
    internal int ReflectionAtlasBuilds => _reflectionOccluders?.AtlasBuilds ?? 0;
    private WaveParticles _localWaves;
    private FftSea _oceanFft;
    private readonly RegionalSeaWeather _regionalSeaWeather = new();
    private FftSurfaceResolve _fftSurface;
    private SwellShelterField _swellShelter;
    private WaveShelterUpdates _shelterUpdates;
    private float _choppiness = 0.0f;
    private double _waveClock;
    private float WaveClock => (float)_waveClock;
    private float _waveScale = 1.0f;
    private Vector2 _weatherBlend = Vector2.Zero;
    private bool _sheltered = false;
    private const float RippleTurnSeconds = 0.7f;
    private const float WhitecapTurnSeconds = 1.4f;
    private const float FoamDriftTurnSeconds = 2.8f;
    private Vector2 _rippleFrom, _rippleTo, _windHeading;
    private float _rippleTurn = 1, _rippleGain = 1, _targetRippleGain = 1;
    private bool _ripplesBound;
    private Vector2 _whitecapHeading, _foamDriftHeading;
    public float WaveRmsMeters => _oceanFft.RmsMeters.Length();
    internal CoastalBathymetry TerrainSurvey => _localWaves.Bed;
    internal Texture2D ImpactEvents => _surf.Events;
    internal CoastalImpactCell[] ImpactCells => _surf.Cells;
    public float MeanDepthAt(Vector2 worldXz) => MeanCoastalDepth(ToCoastXZ(worldXz));
    public float EnvironmentRate
    {
        private get => _environmentRate;
        set
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (_environmentRate == value) return;
            _environmentRate = value;
            _shoreQueryVersion++;
        }
    }

    ulong IShoreWaterField.ShoreQueryVersion => ShoreQueryVersion;
    bool IShoreWaterField.SupportsParallelReads => true;

    private ulong ShoreQueryVersion
    {
        get
        {
            if (_pools == null) throw new InvalidOperationException("The island's shore water has not been initialized.");
            RefreshFrame();
            ulong fft = _oceanFft.ShoreSamplingVersion, particles = _localWaves.ShoreSamplingVersion;
            if (_seenFftVersion != fft || _seenParticleVersion != particles)
            {
                _seenFftVersion = fft;
                _seenParticleVersion = particles;
                _shoreQueryVersion++;
            }
            return _shoreQueryVersion;
        }
    }

    public override void _Ready()
    {
        _shoreQueryVersion++;
        if (_shelterUpdates != null)
        {
            ReattachCoast();
            return;
        }
        _water = (ShaderMaterial)MaterialOverride;
        SetGridShape(new(GridHalfIntervals, OceanSurfaceGrid.MinimumCellMeters,
            removedIntervals: OceanSurfaceGrid.CoastReferenceHalfIntervals - GridHalfIntervals));
        _surf = GetNode<Surf>("Surf");
        _fronts = GetNode<CrestFronts>("CrestFronts");
        _foam = GetNode<FoamTransport>("FoamTransport");
        _spindrift = GetNode<Spindrift>("Spindrift");
        _localWaves = GetNode<WaveParticles>("WaveParticles");
        _oceanFft = GetNode<FftSea>("FFTSea");
        RefreshFrame();
        BindCirculation();
        BindSeaComponents();
        ObserveReflectionOccluders();
        SetOffshoreRise(OffshoreRiseMeters);
        SetSeaState(Vector2.Zero);
        UpdateDisplacementFields(0, 0, 0);
        InitializeTide();
        PrepareWallSpray();
        InitializeHills();
    }

    public override void _ExitTree()
    {
        _fftSurface?.Dispose();
        _fftSurface = null;
        ClearVoyageObstacleWater();
        ReleaseHills();
        _offshoreFoam?.ResetHistory();
        _shoreQueryVersion++;
        _reflectionOccluders?.Dispose();
        _reflectionOccluders = null;
        if (_shelterUpdates == null) return;
        _shelterUpdates.CoastChanged -= PublishImpactCoast;
        _shelterUpdates.Detach();
        RequestReady();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        _shelterUpdates?.CloseCrossing();
        _swellShelter?.Shutdown();
        _backwash?.Dispose();
    }

    private void ReattachCoast()
    {
        RefreshFrame();
        PrepareFftSurface();
        ObserveReflectionOccluders();
        _surf.BindSea(_windHeading);
        if (_rockWaterlines != null) _surf.BindRockWaterlines(_rockWaterlines);
        if (_worldWind is Vector2 wind) ApplyLocalAirVelocity(wind);
        _shelterUpdates.CoastChanged += PublishImpactCoast;
        BindImpactFields();
        if (GodotObject.IsInstanceValid(_barrierStation) && _barrierStation.IsAncestorOf(this))
            BindWaveBarriers(_barrierStation);
        else _barrierStation = null;
        InitializeHills();
    }

    private void ObserveReflectionOccluders()
    {
        if (RenderingServer.GetRenderingDevice() != null)
            _reflectionOccluders = new SeaReflectionOccluders(this, _water, _fronts.SkyReflectionMaterial);
    }

    private void BindCirculation()
    {
        ArgumentNullException.ThrowIfNull(Survey);
        _current = Survey.CreateCirculation();
        _water.SetShaderParameter("shoal_radii_m", Survey.ShoalRadiiMeters);
        _water.SetShaderParameter("eddy_center_m", Survey.EddyCenterMeters);
        _water.SetShaderParameter("current_speeds", Survey.FairStormCurrentMps);
        _water.SetShaderParameter("eddy_motion", new Vector4(_current.Wander, _current.Frequency, _current.Spin, _current.EddyRadiusSquared));
    }

    private void RefreshFrame()
    {
        var pose = GlobalTransform;
        if (_frame != null && _pose == pose) return;
        var east = pose.Basis.X;
        if (!pose.Basis.Y.IsEqualApprox(Vector3.Up) || !pose.Basis.Z.IsEqualApprox(new Vector3(-east.Z, 0, east.X))
            || !Mathf.IsZeroApprox(east.Y))
            throw new InvalidOperationException("Coastal water requires a level rigid station transform.");
        _shoreQueryVersion++;
        _frame = new CoastFrame(new WorldXZ(new(pose.Origin.X, pose.Origin.Z)), new(east.X, east.Z));
        _pose = pose;
        if (_hillRuntimeEnabled || _voyageEnabled) RefreshHillFrame();
        RefreshOffshoreFloatFrame();
        RefreshVoyageObstacleFrame();
        _water.SetShaderParameter("coast_from_world", pose.AffineInverse());
        _shelf?.SetShaderParameter("coast_from_world", pose.AffineInverse());
        if (_worldWind is Vector2 wind) ApplyLocalAirVelocity(wind);
        if (_swellShelter != null && _worldSwell is { } swell) _oceanFft.SetOffshoreSwell(ToCoastSwell(swell));
    }

    public Vector2 ToCoastXZ(Vector2 worldXz)
    {
        RefreshFrame();
        return TransformToCoastXZ(worldXz);
    }

    private Vector2 TransformToCoastXZ(Vector2 worldXz)
    {
        var local = _frame.ToCoast(new WorldXZ(new(worldXz.X, worldXz.Y))).Point;
        return new(local.X, local.Y);
    }

    public void SetOffshoreRise(float meters)
    {
        if (!float.IsFinite(meters) || meters < 0 || meters > MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(meters));
        if (OffshoreRiseMeters != meters) _shoreQueryVersion++;
        OffshoreRiseMeters = meters;
        _water.SetShaderParameter("offshore_rise_m", meters);
        _shelf?.SetShaderParameter("offshore_rise_m", meters);
        _fronts.SetOffshoreRise(meters);
        _localWaves.SetOffshoreRise(meters);
    }

    internal void BindWaveBarriers(Node3D station)
    {
        _shoreQueryVersion++;
        _shelterUpdates.Bind(new WaveBarrierGeometry(station, this, _localWaves.Bed), OffshoreRiseMeters);
        _barrierStation = station;
        if (ImpactEvents != null) _foam.BindWetReceivers(station, this, _surf.WetHistory);
    }

    private void PublishImpactCoast(CoastalImpactCell[] cells)
    {
        if (ReferenceEquals(_surf.Cells, cells))
        {
            if (ImpactEvents != null) _foam.RefreshWetReceivers();
            return;
        }
        _surf.Rebuild(cells);
        RefreshSpecialCoast(cells);
        if (ImpactEvents != null) _foam.RebuildImpactFootprints(cells);
    }

    internal long ShelterPublicationCount => _swellShelter.PublishedSteps;
    internal float SwellTransmissionAt(Vector2 source) => _swellShelter.TransmissionAt(source);
    internal bool SquareSeaPreview
    {
        get => _oceanFft.CrossSeaPreview.Requested;
        set => _oceanFft.CrossSeaPreview.Requested = value;
    }

    private float MeanLocalHeight(Vector2 coastXz) =>
        TideLevel + (OffshoreRiseMeters == 0f ? 0f : _localWaves.Bed.OffshoreRiseAt(coastXz, OffshoreRiseMeters));

    internal void BindShelf(ShaderMaterial shelf)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        if (!shelf.ResourceLocalToScene)
            throw new ArgumentException("The caustic receiver must belong to this island.", nameof(shelf));
        _shelf = shelf;
        BindTideMaterial(shelf);
        _backwash.Bind(shelf);
        _rockWaterlines?.Bind(shelf);
        shelf.SetShaderParameter("coast_from_world", GlobalTransform.AffineInverse());
        _foam.BindBeach(shelf);
        BindGridShape(shelf);
        foreach (string name in new[] { "breakup", "wind_sea_detail", "orbital_steepness", "offshore_rise_m", "ocean_wind",
            "ripple_headings", "ripple_blend", "rock_lap_activity", "voyage_grid_center" })
            shelf.SetShaderParameter(name, _water.GetShaderParameter(name));
        shelf.SetShaderParameter(SurfaceUniform.ShelfSky, _water.GetShaderParameter(SurfaceUniform.SkyFill));
        _oceanFft.BindTo(shelf);
        UpdateShelfLighting();
    }

    private void UpdateShelfLighting()
    {
        if (_shelf == null) return;
        _shelf.SetShaderParameter(SurfaceUniform.WaveClock, WaveClock);
        _shelf.SetShaderParameter(SurfaceUniform.SwashActivity, 1f - _weatherBlend.Y);
        _shelf.SetShaderParameter(SurfaceUniform.ShelfCaustics, _rippleGain * (1f - _weatherBlend.Y) * (1f - 0.8f * _weatherBlend.X));
        _localWaves.BindTo(_shelf);
    }

    private void BindSeaComponents()
    {
        Vector2 wind = (Vector2)_water.GetShaderParameter(SurfaceUniform.OceanWind);
        if (!(wind.IsFinite() && wind.LengthSquared() > 0.0f))
            throw new InvalidOperationException("The FFT sea needs a nonzero wind direction.");
        _choppiness = (float)_water.GetShaderParameter("orbital_steepness");
        if (!(float.IsFinite(_choppiness) && _choppiness >= 0.0f && _choppiness <= 1.0f))
            throw new InvalidOperationException("Ocean choppiness must lie in [0, 1].");
        wind = wind.Normalized();
        _whitecapHeading = _foamDriftHeading = wind;
        _water.SetShaderParameter(SurfaceUniform.OceanWind, wind);
        _water.SetShaderParameter(SurfaceUniform.FoamDrift, wind);
        _rippleFrom = _rippleTo = _windHeading = wind;
        UpdateRipples(0);
        _surf.BindSea(wind);
        _surveyRuntime = Survey.AcquireRuntime();
        _localWaves.Setup(wind, _surveyRuntime.Bathymetry, OffshoreRiseMeters);
        var incoming = ToCoastSwell(_worldSwell ?? OffshoreSwellState.Fair);
        var swellHeading = incoming.Primary.SignificantHeightMeters > 0 ? incoming.Primary.Heading : incoming.Secondary.Heading;
        _swellShelter = new SwellShelterField(_localWaves.Bed, swellHeading);
        _shelterUpdates = new WaveShelterUpdates(_swellShelter, _localWaves, swellHeading, OffshoreRiseMeters);
        _water.SetShaderParameter(SurfaceUniform.ShoreHeading, swellHeading);
        _shelterUpdates.CoastChanged += PublishImpactCoast;
        WaveProfile?.Configure(_oceanFft);
        _oceanFft.Setup(wind, _swellShelter, incoming);
        PrepareFftSurface();
        _fronts.Setup(wind, _choppiness, _water, _localWaves.Bed, CrestParcelDisplacement, _localWaves);
        _foam.Setup(wind);
        BindImpactFields();
    }

    private void PrepareFftSurface()
    {
        if (RenderingServer.GetRenderingDevice() != null && _water.Shader.ResourcePath == FftSurfaceResolve.SurfaceShader)
            _fftSurface = new FftSurfaceResolve(_oceanFft, _water);
    }

    private void BindImpactFields()
    {
        if (ImpactEvents != null)
        {
            _foam.BindImpactEvents(ImpactEvents);
            _foam.BindImpactMaps(_water);
            _foam.BindLandingMaps(_surf.SprayHistory, _water);
        }
    }

    public void SetSeaState(Vector2 blend)
    {
        if (!(blend.IsFinite() && blend == blend.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Sea state weights must lie in [0, 1].");
        if (_weatherBlend != blend) _shoreQueryVersion++;
        if (!_worldSwell.HasValue && _weatherBlend.X != blend.X)
            _oceanFft.SetOffshoreSwell(ToCoastSwell(OffshoreSwellState.Fair.BlendTo(OffshoreSwellState.Storm, blend.X)));
        _weatherBlend = blend;
        if (blend.Y == 1f) _offshoreFoam?.ResetHistory();
        _water.SetShaderParameter("squall", blend.X);
        _water.SetShaderParameter("anomaly", blend.Y);
        _water.SetShaderParameter("rock_lap_activity", 1f - blend.Y);
        _shelf?.SetShaderParameter("rock_lap_activity", 1f - blend.Y);
        UpdateVoyageObstacleWater();
    }

    internal void SetOffshoreSwell(OffshoreSwellState worldSwell)
    {
        worldSwell.Validate();
        _worldSwell = worldSwell;
        if (_swellShelter == null) return;
        RefreshFrame();
        _oceanFft.SetOffshoreSwell(ToCoastSwell(worldSwell));
        UpdateVoyageObstacleWater();
    }

    private OffshoreSwellState ToCoastSwell(OffshoreSwellState world) =>
        new(ToCoastSource(world.Primary), ToCoastSource(world.Secondary));

    private SwellSource ToCoastSource(SwellSource source)
    {
        var heading = _frame.ToCoastDirection(new(source.Heading.X, source.Heading.Y));
        return new(new Vector2(heading.X, heading.Y).Normalized(), source.PeakPeriodSeconds, source.SignificantHeightMeters, source.SpreadPower);
    }

    public override void _Process(double deltaSeconds)
    {
        long phase = UpdateMeasured == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        // Physics catch-up may share queries only until the next render-time sea update starts.
        _shoreQueryVersion++;
        RefreshFrame();
        _reflectionOccluders?.Update();
        float delta = (float)deltaSeconds * EnvironmentRate;
        float waveSeconds = delta * Mathf.Lerp(1.0f, CalmClockRate, _weatherBlend.Y);
        AdvanceWaveClock(waveSeconds);
        var observer = GetViewport().GetCamera3D();
        UpdateSurfaceObserver(observer);
        _water.SetShaderParameter(SurfaceUniform.WaveClock, WaveClock);
        UpdateRipples(delta);
        UpdateFoamWind(delta);
        phase = MeasureUpdate(UpdateStage.Observer, phase);
        phase = UpdateDisplacementFields((float)deltaSeconds, delta, waveSeconds, phase);
        UpdateTide(deltaSeconds);
        UpdateSpecialWaves(waveSeconds);
        UpdateOffshoreFloatMaterials();
        if (_voyageCoastActive) UpdateBackwash();
        phase = MeasureUpdate(UpdateStage.WaveFields, phase);
        UpdateSurfaceObservation(observer, delta, deltaSeconds, phase);
    }

    private void AdvanceWaveClock(float elapsed)
    {
        double next = _waveClock + elapsed;
        if (elapsed < 0f || !FftSea.SupportsClock(next))
            throw new ArgumentOutOfRangeException(nameof(elapsed), "The step exceeds the supported wave clock.");
        _waveClock = next;
    }

    internal enum UpdateStage { Observer, SpectralField, LocalWaveField, WaveFields, Crests, OffshoreFoam, ShoreFoam, Spindrift }
    internal Action<UpdateStage, long> UpdateMeasured { get; set; }

    private long MeasureUpdate(UpdateStage stage, long started)
    {
        if (started == 0 || UpdateMeasured == null) return 0;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateMeasured(stage, now - started);
        return now;
    }

    private void UpdateSurfaceObservation(Camera3D observer, float delta, double realSeconds, long phase)
    {
        _fronts.DrawBeachRollers = _voyageCoastVisuals;
        _fronts.UpdateFronts(observer, WaveClock, _weatherBlend, _waveScale, _oceanFft, _water,
            CrestFronts.ClockChange.Continuous, TideLevel);
        phase = MeasureUpdate(UpdateStage.Crests, phase);
        // The interpolated camera can still carry the preceding world origin on the rebase frame.
        if (observer != null && _weatherBlend.Y < 1f)
            _offshoreFoam?.Advance(TransformToCoastXZ(Xz(observer.GlobalPosition)), delta, (float)realSeconds);
        else _offshoreFoam?.ResetHistory();
        phase = MeasureUpdate(UpdateStage.OffshoreFoam, phase);
        if (_voyageCoastVisuals)
        {
            _surf.Advance(_waveClock, _oceanFft.IncidentHeading, _weatherBlend, _water, _oceanFft,
                _localWaves, OffshoreRiseMeters, TideLevel, realSeconds, observer, _backwash.PublishedUpperHeight);
            _foam.UpdateTransport(delta, _waveClock, _weatherBlend, _water, EnvironmentRate);
        }
        phase = MeasureUpdate(UpdateStage.ShoreFoam, phase);
        var eye = observer?.GlobalPosition ?? Vector3.Zero;
        float planeHeight = ObserverSeaLevel(ToCoastXZ(Xz(eye)));
        _spindrift.UpdateFrom(observer, _water, _sheltered, planeHeight,
            _voyageEnabled ? Spindrift.Observation.Voyage : Spindrift.Observation.CoastalSurvey);
        MeasureUpdate(UpdateStage.Spindrift, phase);
    }

    public void SetSheltered(bool inside)
    {
        _sheltered = inside;
    }

    internal void SetRegionalSeaWeather(AirConditions regional) => _regionalSeaWeather.SetRegionalReading(regional);

    public void SetAirVelocity(Vector2 velocity)
    {
        if (!velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(velocity));
        RefreshFrame();
        _worldWind = velocity;
        ApplyLocalAirVelocity(velocity);
    }

    private void ApplyLocalAirVelocity(Vector2 worldVelocity)
    {
        var local = _frame.ToCoastDirection(new(worldVelocity.X, worldVelocity.Y));
        Vector2 velocity = new(local.X, local.Y);
        SetPoolWind(velocity);
        float speed = velocity.Length();
        _water.SetShaderParameter(SurfaceUniform.WindSpeed, speed);
        if (speed > 0) _windHeading = velocity / speed;
        _targetRippleGain = Mathf.Min(speed / AirConditions.FairSpeed, 1) *
            Mathf.Lerp(1, 1.4f, Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, speed));
        _oceanFft.SetAirVelocity(velocity);
        _localWaves.SetAirVelocity(velocity);
        ((ShaderMaterial)_spindrift.ProcessMaterial).SetShaderParameter(SurfaceUniform.ParticleWind, velocity);
        _surf.SetAirVelocity(velocity);
    }

    private void UpdateFoamWind(float seconds)
    {
        var whitecap = HorizontalWind.TurnToward(_whitecapHeading, _windHeading, seconds, WhitecapTurnSeconds);
        var drift = HorizontalWind.TurnToward(_foamDriftHeading, _windHeading, seconds, FoamDriftTurnSeconds);
        if (whitecap == _whitecapHeading && drift == _foamDriftHeading) return;
        _whitecapHeading = whitecap;
        _foamDriftHeading = drift;
        _water.SetShaderParameter(SurfaceUniform.OceanWind, whitecap);
        _water.SetShaderParameter(SurfaceUniform.FoamDrift, drift);
        _shelf?.SetShaderParameter(SurfaceUniform.OceanWind, whitecap);
        _fronts.SetWindHeading(whitecap);
        _foam.SetWindHeadings(whitecap, drift);
    }

    internal void SetCrestWeather(AirConditions air, float wallCover)
    {
        _spindrift.SetWallWind(wallCover, air.WindSpeed);
        float mmPerHour = air.RainRate;
        if (!float.IsFinite(mmPerHour) || mmPerHour < 0) throw new ArgumentOutOfRangeException(nameof(mmPerHour));
        if (_crestRainRate == mmPerHour) return;
        _crestRainRate = mmPerHour;
        _poolSurface?.SetShaderParameter("rain_mm_h", mmPerHour);
        var material = (ShaderMaterial)_spindrift.ProcessMaterial;
        material.SetShaderParameter("driving_rain", Mathf.SmoothStep(0, RainWater.ReferenceRainRate, mmPerHour));
    }

    private void UpdateRipples(float delta)
    {
        float target = _targetRippleGain * _oceanFft.CrossSeaPreview.ShortWaveGain;
        if (_ripplesBound && _rippleTurn >= 1 && _rippleTo.IsEqualApprox(_windHeading) && _rippleGain == target)
            return;
        if (_rippleTurn >= 1 && !_rippleTo.IsEqualApprox(_windHeading))
        {
            _rippleFrom = _rippleTo;
            _rippleTo = _windHeading;
            _rippleTurn = 0;
        }
        _rippleTurn = Mathf.Min(1, _rippleTurn + delta / RippleTurnSeconds);
        _rippleGain = Mathf.Lerp(target, _rippleGain, Mathf.Exp(-delta / RippleTurnSeconds));
        if (Mathf.IsEqualApprox(_rippleGain, target)) _rippleGain = target;
        var headings = new Vector4(_rippleFrom.X, _rippleFrom.Y, _rippleTo.X, _rippleTo.Y);
        float blend = Mathf.SmoothStep(0, 1, _rippleTurn);
        _water.SetShaderParameter(SurfaceUniform.RippleHeadings, headings);
        _water.SetShaderParameter(SurfaceUniform.RippleBlend, blend);
        _shelf?.SetShaderParameter(SurfaceUniform.RippleHeadings, headings);
        _shelf?.SetShaderParameter(SurfaceUniform.RippleBlend, blend);
        _water.SetShaderParameter(SurfaceUniform.RippleGain, _rippleGain);
        _ripplesBound = true;
    }

    public void UpdateScattering(DirectionalLight3D sun, Godot.Environment atmosphere, DirectionalLight3D moon = null)
    {
        ArgumentNullException.ThrowIfNull(sun);
        ArgumentNullException.ThrowIfNull(atmosphere);
        var color = sun.LightColor.SrgbToLinear();
        var irradiance = new Vector4(color.R, color.G, color.B, 0.0f) * (sun.Visible ? sun.LightEnergy : 0.0f);
        irradiance.W = atmosphere.AmbientLightEnergy;
        var sky = atmosphere.AmbientLightColor.SrgbToLinear();
        var skyFill = new Vector3(sky.R, sky.G, sky.B) * irradiance.W;
        var sunDirection = sun.GlobalBasis.Z.Normalized();
        _water.SetShaderParameter(SurfaceUniform.SkyFill, skyFill);
        _shelf?.SetShaderParameter(SurfaceUniform.ShelfSky, skyFill);
        _surf.SetLighting(skyFill, MistLightDirection(sun, sunDirection, moon));
        _spindrift.SetInstanceShaderParameter(SurfaceUniform.SpraySky, skyFill);
        _water.SetShaderParameter(SurfaceUniform.DirectionToSun, sunDirection);
        _water.SetShaderParameter(SurfaceUniform.SunIrradiance, irradiance);
    }

    private static Vector3 MistLightDirection(DirectionalLight3D sun, Vector3 sunDirection, DirectionalLight3D moon)
    {
        float sunlight = sun.Visible ? sun.LightEnergy : 0f;
        if (moon is { Visible: true } && moon.LightEnergy > sunlight) return moon.GlobalBasis.Z.Normalized();
        return sunlight > 0f ? sunDirection : Vector3.Zero;
    }

    private long UpdateDisplacementFields(float frameSeconds, float environmentSeconds, float waveSeconds, long phase = 0)
    {
        _regionalSeaWeather.Advance(environmentSeconds);
        _waveScale = _oceanFft.AdvanceField(_waveClock, environmentSeconds, _weatherBlend, StormWaveScale,
            DeadCalmWaveScale, _regionalSeaWeather.StormSwellWeight);
        if (_voyageEnabled) _oceanFft.BindSurfaceSlopeCovariance(_water);
        _fftSurface?.Publish();
        phase = MeasureUpdate(UpdateStage.SpectralField, phase);
        RefreshHills(false, waveSeconds);
        ReadTide();
        UpdateVoyageObstacleWater();
        _water.SetShaderParameter(SurfaceUniform.WaveScale, _waveScale);
        if (!_voyageCoastActive)
        {
            if (_oceanFft.CrossSeaPreview.Blend == 0f && _oceanFft.CrossingShelter != null)
            {
                BindCrossingShelter();
                if (_shelf != null) _oceanFft.BindTo(_shelf);
            }
            _oceanFft.BindTo(_water);
            return MeasureUpdate(UpdateStage.LocalWaveField, phase);
        }
        AdvanceWaveShelter(frameSeconds, waveSeconds);
        _localWaves.UpdateField(WaveClock, _weatherBlend, TideLevel);
        _localWaves.BindTo(_water);
        UpdateShelfLighting();
        return MeasureUpdate(UpdateStage.LocalWaveField, phase);
    }

    internal void AdvanceWaveShelter(float realDeltaSeconds, float waveDeltaSeconds)
    {
        if (waveDeltaSeconds > 0) _shoreQueryVersion++;
        var preview = _oceanFft.CrossSeaPreview;
        var heading = _oceanFft.IncidentHeading;
        BindCrossingShelter();
        _water.SetShaderParameter(SurfaceUniform.ShoreHeading, heading);
        _shelterUpdates.Advance(realDeltaSeconds, waveDeltaSeconds, OffshoreRiseMeters, heading,
            Mathf.Lerp(_oceanFft.SwellPeakM, CrossSea.PrimaryLength, preview.Blend));
        _oceanFft.BindTo(_water);
        if (_shelf != null) _oceanFft.BindTo(_shelf);
    }

    private void BindCrossingShelter()
    {
        _shelterUpdates.SetCrossing(_oceanFft.CrossSeaPreview);
        _oceanFft.CrossingShelter = _shelterUpdates.CrossingField;
    }

    public float SampleHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite())
            throw new InvalidOperationException("Surface coordinates must be finite.");
        return ResolveShorePoint(ToCoastXZ(worldXz)).Height;
    }

    public DriftWater SampleDrift(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        var point = ResolveShorePoint(ToCoastXZ(worldXz));
        return new(point.Height, ShoreVelocity(in point));
    }

    ShoreWaterPoint IShoreWaterField.ResolveShorePoint(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        return ResolveShorePoint(TransformToCoastXZ(worldXz));
    }

    Vector2 IShoreWaterField.ShoreVelocity(in ShoreWaterPoint point) => ShoreVelocity(in point);

    private ShoreWaterPoint ResolveShorePoint(Vector2 local)
    {
        if (_pools.TryGetIsolatedLevel(local, out float level)) return new(_pose.Origin.Y + level, local, local, true);
        var parcel = FindWaveSource(local);
        float height = AttenuatedParcelHeight(local, parcel.Height, parcel.Attenuation);
        return new(_pose.Origin.Y + height, local, parcel.Source, false, parcel.Attenuation, parcel.GridSpan);
    }

    private Vector2 ShoreVelocity(in ShoreWaterPoint point)
    {
        var velocity = LocalShoreVelocity(in point);
        var world = _frame.ToWorldDirection(new(velocity.X, velocity.Y));
        return new(world.X, world.Y);
    }

    internal WadingWaterColumn SampleWadingColumn(Vector2 coastXz)
    {
        RefreshFrame();
        var point = ResolveShorePoint(coastXz);
        var survey = TerrainSurvey;
        float depth = _voyageEnabled && !survey.Bounds.HasPoint(coastXz)
            ? OffshoreVoyageDepthAt(coastXz) : survey.ShoreProfile(coastXz, 0f).Depth;
        return new(point.Height - _pose.Origin.Y, -depth, LocalShoreVelocity(in point));
    }

    private Vector2 LocalShoreVelocity(in ShoreWaterPoint point)
    {
        if (point.Isolated) return Vector2.Zero;
        var orbital = SurfaceOrbitalVelocity(point.Source, point.GridSpan) * Mathf.Lerp(1, CalmClockRate, _weatherBlend.Y);
        var current = _current.VelocityAt(new CoastXZ(new(point.Local.X, point.Local.Y)), new(_foamDriftHeading.X, _foamDriftHeading.Y), WaveClock, _weatherBlend.X);
        var velocity = orbital + new Vector2(current.X, current.Y) * (1 - _weatherBlend.Y);
        return velocity * point.Attenuation;
    }

    private readonly record struct WaveParcel(Vector2 Source, float Height, float Attenuation, float GridSpan);

    private WaveParcel FindWaveSource(Vector2 coastXz)
    {
        var source = coastXz;
        WaveParcel best = default;
        var bestError = float.PositiveInfinity;
        var eventInverse = new EventSurfaceInverse();
        // The buoy supplies a displaced position. Solve the horizontal orbital motion before reading elevation.
        for (int step = 0; step < MaxInverseSteps; step++)
        {
            var wave = SampleFft(source, out float attenuation, out float span);
            var orbit = Xz(wave);
            var residual = source + orbit - coastXz;
            var error = residual.LengthSquared();
            if (error < bestError)
            {
                best = new(source, wave.Y, attenuation, span);
                bestError = error;
            }
            if (error <= WaterlinePrecisionM * WaterlinePrecisionM)
                break;
            if (_oceanFft.Events.Mask != 0 && eventInverse.TryStep(source, residual, out var correction))
                source -= correction;
            else
                source -= step < FixedPointSteps ? residual : InverseStep(source, orbit, residual);
        }
        if (!float.IsFinite(bestError)) throw new InvalidOperationException("No finite wave source matched the water query.");
        return best;
    }

    // The visible interface is the displaced PlaneMesh triangles, even between FFT sample locations.
    internal float SampleRenderedHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        var local = ToCoastXZ(worldXz);
        if (_pools.TryGetIsolatedLevel(local, out float level)) return _pose.Origin.Y + level;
        if (OutsideSurfaceGrid(local)) return ResolveShorePoint(local).Height;
        return _pose.Origin.Y + SampleLocalTriangle(local);
    }

    private float SampleLocalTriangle(Vector2 local)
    {
        var triangle = LocateSurfaceTriangle(local, out _, out var weights);
        return triangle.InterpolateHeight(weights);
    }

    private Vector2I SurfaceCellAt(Vector2 source)
    {
        var relative = source - _surfaceGridCenter;
        var grid = new Vector2(SignedGridParameter(relative.X), SignedGridParameter(relative.Y));
        var cell = (Vector2I)((grid + Vector2.One) * _grid.HalfIntervals).Floor();
        int last = (int)(2f * _grid.HalfIntervals) - 1;
        return cell.Clamp(Vector2I.Zero, new Vector2I(last, last));
    }

    private SurfaceTriangle LocateSurfaceTriangle(Vector2 local, out Vector2I cell, out Vector3 weights)
    {
        // The bounded horizontal orbit keeps the rendered cell at or next to the original lattice position.
        cell = SurfaceCellAt(local);
        if (TryLocateSurfaceTriangle(local, ref cell, NominalSurfaceWalkSteps, out var triangle, out weights)) return triangle;
        cell = SurfaceCellAt(FindWaveSource(local).Source);
        if (TryLocateSurfaceTriangle(local, ref cell, MaxInverseSteps, out triangle, out weights)) return triangle;
        throw new InvalidOperationException($"Cannot locate ocean grid triangle at {local}.");
    }

    private bool TryLocateSurfaceTriangle(Vector2 local, ref Vector2I cell, int stepLimit, out SurfaceTriangle triangle, out Vector3 weights)
    {
        triangle = default;
        weights = default;
        int limit = (int)(2f * _grid.HalfIntervals);
        for (int step = 0; step < stepLimit; step++)
        {
            if ((uint)cell.X >= limit || (uint)cell.Y >= limit) return false;
            Vector3 left = GridVertex(cell + Vector2I.Down), right = GridVertex(cell + Vector2I.Right);
            Vector2 diagonal = Xz(right - left);
            bool lower = diagonal.Cross(local - Xz(left)) <= 0;
            Vector3 corner = GridVertex(lower ? cell : cell + Vector2I.One);
            triangle = new SurfaceTriangle(corner, left, right);
            weights = triangle.Weights(local);
            if (weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance) return true;
            // Horizontal orbital displacement can put the visible point in the neighbouring grid cell.
            cell += lower ? (weights.Y < weights.Z ? Vector2I.Up : Vector2I.Left)
                : (weights.Y < weights.Z ? Vector2I.Right : Vector2I.Down);
        }
        return false;
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    private Vector3 CrestParcelDisplacement(Vector2 source, float span)
    {
        float attenuation = _pools.Attenuation(source);
        var wave = UnrestrictedSurfaceDisplacement(source, span, attenuation, out var hill);
        var point = source + Xz(LimitSurfaceOrbit(source, wave));
        float mean = ParcelMeanHeight(point, attenuation);
        float incident = mean + wave.Y + LocalParcelWave(point, attenuation);
        float height = _backwash.ResolveHeight(point, incident) - mean - hill.X;
        // Crest tracking expresses orbit in spectral units and tests local breaking above the broad hill.
        var orbit = _choppiness > 0f ? Xz(wave) / _choppiness : Vector2.Zero;
        return new Vector3(orbit.X, height, orbit.Y);
    }

    private float SignedGridParameter(float position) => Mathf.Sign(position) * _grid.Parameter(Mathf.Abs(position));

    internal Vector3 GridVertex(Vector2I index)
    {
        Vector2 uv = (Vector2)index / _grid.HalfIntervals - Vector2.One;
        var relative = new Vector2(Mathf.Sign(uv.X) * _grid.Radius(Mathf.Abs(uv.X)),
            Mathf.Sign(uv.Y) * _grid.Radius(Mathf.Abs(uv.Y)));
        var source = _surfaceGridCenter + relative;
        float span = _grid.SpanAtRadius(Mathf.Max(Mathf.Abs(relative.X), Mathf.Abs(relative.Y)));
        float attenuation = _pools.Attenuation(source);
        var wave = SurfaceDisplacement(source, span, attenuation, out _);
        var xz = source + Xz(wave);
        return new Vector3(xz.X, AttenuatedParcelHeight(xz, wave.Y, attenuation), xz.Y);
    }

    private Vector3 SampleFft(Vector2 source, out float attenuation, out float span)
    {
        span = FftGridInterval(source);
        attenuation = _pools.Attenuation(source);
        return SurfaceDisplacement(source, span, attenuation, out _);
    }

    private Vector2 InverseStep(Vector2 source, Vector2 orbit, Vector2 residual)
    {
        var along = SampleFft(source + Vector2.Right * OrbitDifferenceM, out _, out _);
        var across = SampleFft(source + Vector2.Down * OrbitDifferenceM, out _, out _);
        var dx = Vector2.Right + (Xz(along) - orbit) / OrbitDifferenceM;
        var dz = Vector2.Down + (Xz(across) - orbit) / OrbitDifferenceM;
        var area = dx.Cross(dz);
        if (area < MinResolvableJacobian)
            return residual * 0.65f;
        return (new Vector2(residual.Cross(dz), dx.Cross(residual)) / area).LimitLength(MaxNewtonStepM);
    }

    private float FftGridInterval(Vector2 source)
    {
        var relative = (source - _surfaceGridCenter).Abs();
        return _grid.SpanAtRadius(Mathf.Max(relative.X, relative.Y));
    }
}
