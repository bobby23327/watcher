using Godot;
using System;

[Tool]
public partial class Ocean : MeshInstance3D, IEnvironmentPlayback, IDriftSea
{
    public const int MaxInverseSteps = 12;
    public const int FixedPointSteps = 3;
    public const float OrbitDifferenceM = 0.025f;
    public const float MinResolvableJacobian = 0.18f;
    public const float MaxNewtonStepM = 6.0f;
    public const float WaterlinePrecisionM = 0.00028f;
    public const int GridBracketSteps = 3;
    public const int GridNewtonSteps = 3;
    public const float InnerGridScale = 112.0f;
    public const float ShelfGridScale = 122.0f;
    public const float HorizonGridScale = 8000.0f;
    public const int HorizonStretchPower = 16;
    public const float GridHalfIntervals = 191.5f;
    public const float CalmClockRate = 0.1f;
    public const float MaxOffshoreRiseM = 60f;
    public float OffshoreRiseMeters { get; private set; } = 18f;
    [ExportGroup("Sea state")]
    [Export(PropertyHint.Range, "1.0,3.2,0.05")]
    public float StormWaveScale { get; set; } = 2.75f;
    [Export(PropertyHint.Range, "0.0,0.08,0.001")]
    public float DeadCalmWaveScale { get; set; } = 0.009f;
    private readonly LandCover _dryGround = new();
    private ShaderMaterial _water;
    private ShaderMaterial _shelf;
    private Surf _surf;
    private CrestFronts _fronts;
    private FoamTransport _foam;
    private Spindrift _spindrift;
    private float _crestRainRate;
    private PlanarReflection _mirror;
    private WaveParticles _localWaves;
    private FftSea _oceanFft;
    private SwellShelterField _swellShelter;
    private WaveShelterUpdates _shelterUpdates;
    private float _choppiness = 0.0f;
    private float _waveClock = 0.0f;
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
    public float MeanDepthAt(Vector2 worldXz) => _localWaves.Bed.SampleWaterColumn(worldXz, OffshoreRiseMeters).X;
    public float EnvironmentRate { private get; set; } = 1;

    public override void _Ready()
    {
        _water = (ShaderMaterial)MaterialOverride;
        _surf = GetNode<Surf>("Surf");
        _fronts = GetNode<CrestFronts>("CrestFronts");
        _foam = GetNode<FoamTransport>("FoamTransport");
        _spindrift = GetNode<Spindrift>("Spindrift");
        _mirror = GetNode<PlanarReflection>("PlanarReflection");
        _localWaves = GetNode<WaveParticles>("WaveParticles");
        _oceanFft = GetNode<FftSea>("FFTSea");
        BindSeaComponents();
        SetOffshoreRise(OffshoreRiseMeters);
        SetSeaState(Vector2.Zero);
        UpdateDisplacementFields(0, 0, 0);
    }

    public override void _ExitTree() => _shelterUpdates?.Shutdown();

    public void SetOffshoreRise(float meters)
    {
        if (!float.IsFinite(meters) || meters < 0 || meters > MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(meters));
        OffshoreRiseMeters = meters;
        _water.SetShaderParameter("offshore_rise_m", meters);
        _shelf?.SetShaderParameter("offshore_rise_m", meters);
        _fronts.SetOffshoreRise(meters);
        _localWaves.SetOffshoreRise(meters);
    }

    internal void BindWaveBarriers(Node3D station)
    {
        _shelterUpdates.Bind(new WaveBarrierGeometry(station, this, _localWaves.Bed), OffshoreRiseMeters);
        if (ImpactEvents != null) _foam.BindWetReceivers(station, this);
    }

    private void PublishImpactCoast(CoastalImpactCell[] cells)
    {
        _surf.Rebuild(cells);
        if (ImpactEvents != null) _foam.RebuildImpactFootprints(cells);
    }

    internal long ShelterPublicationCount => _swellShelter.PublishedSteps;
    internal float SwellTransmissionAt(Vector2 source) => _swellShelter.TransmissionAt(source);

    private float MeanHeightAt(Vector2 worldXz) => _localWaves.Bed.OffshoreRiseAt(worldXz, OffshoreRiseMeters);

    internal void BindShelf(ShaderMaterial shelf)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        if (!shelf.ResourceLocalToScene)
            throw new ArgumentException("The caustic receiver must belong to this island.", nameof(shelf));
        _shelf = shelf;
        _foam.BindBeach(shelf);
        foreach (string name in new[] { "breakup", "wind_sea_detail", "orbital_steepness", "offshore_rise_m", "ocean_wind", "ripple_headings", "ripple_blend" })
            shelf.SetShaderParameter(name, _water.GetShaderParameter(name));
        shelf.SetShaderParameter("shelf_sky_irradiance", _water.GetShaderParameter("sea_sky_fill"));
        _oceanFft.BindTo(shelf);
        UpdateShelfLighting();
    }

    private void UpdateShelfLighting()
    {
        if (_shelf == null) return;
        _shelf.SetShaderParameter("wave_clock", _waveClock);
        _shelf.SetShaderParameter("swash_activity", 1f - _weatherBlend.Y);
        _shelf.SetShaderParameter("caustic_strength", _rippleGain * (1f - _weatherBlend.Y) * (1f - 0.8f * _weatherBlend.X));
        _localWaves.BindTo(_shelf);
    }

    private void BindSeaComponents()
    {
        Vector2 wind = (Vector2)_water.GetShaderParameter("ocean_wind");
        if (!(wind.IsFinite() && wind.LengthSquared() > 0.0f))
            throw new InvalidOperationException("The FFT sea needs a nonzero wind direction.");
        _choppiness = (float)_water.GetShaderParameter("orbital_steepness");
        if (!(float.IsFinite(_choppiness) && _choppiness >= 0.0f && _choppiness <= 1.0f))
            throw new InvalidOperationException("Ocean choppiness must lie in [0, 1].");
        wind = wind.Normalized();
        _whitecapHeading = _foamDriftHeading = wind;
        _water.SetShaderParameter("ocean_wind", wind);
        _water.SetShaderParameter("foam_drift_heading", wind);
        _rippleFrom = _rippleTo = _windHeading = wind;
        UpdateRipples(0);
        _surf.BindSea(wind);
        _localWaves.Setup(wind, OffshoreRiseMeters);
        var swellHeading = FftSeaSpectrum.OffshoreSwellHeading(wind, 0);
        _swellShelter = new SwellShelterField(_localWaves.Bed, swellHeading);
        _shelterUpdates = new WaveShelterUpdates(_swellShelter, _localWaves, swellHeading, OffshoreRiseMeters);
        _water.SetShaderParameter("shore_wave_heading", swellHeading);
        _shelterUpdates.CoastChanged += PublishImpactCoast;
        _oceanFft.Setup(wind, _swellShelter);
        _fronts.Setup(wind, _choppiness, _water, _localWaves.Bed);
        _foam.Setup(wind);
        if (ImpactEvents != null)
        {
            _foam.BindImpactEvents(ImpactEvents);
            _foam.BindImpactMaps(_water);
        }
    }

    public void SetSeaState(Vector2 blend)
    {
        if (!(blend.IsFinite() && blend == blend.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Sea state weights must lie in [0, 1].");
        _weatherBlend = blend;
        _water.SetShaderParameter("squall", blend.X);
        _water.SetShaderParameter("anomaly", blend.Y);
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        float waveSeconds = delta * Mathf.Lerp(1.0f, CalmClockRate, _weatherBlend.Y);
        _waveClock += waveSeconds;
        _water.SetShaderParameter("wave_clock", _waveClock);
        UpdateRipples(delta);
        UpdateFoamWind(delta);
        UpdateDisplacementFields((float)deltaSeconds, delta, waveSeconds);
        var observer = GetViewport().GetCamera3D();
        _fronts.UpdateFronts(observer, _waveClock, _weatherBlend, _waveScale, _oceanFft, _water);
        _surf.Advance(_waveClock, _oceanFft.SwellHeading, _weatherBlend, _water, _oceanFft, _localWaves.Bed, OffshoreRiseMeters);
        _foam.UpdateTransport(delta, _waveClock, _weatherBlend, _water, EnvironmentRate);
        var eye = observer?.GetCameraTransform().Origin ?? Vector3.Zero;
        float planeHeight = MeanHeightAt(new Vector2(eye.X, eye.Z));
        UpdateReflection(observer, (float)deltaSeconds, planeHeight);
        _spindrift.UpdateFrom(observer, _water, _sheltered, planeHeight);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_weatherBlend.Y > 0.0f) _dryGround.Check(GetViewport().GetCamera3D());
    }

    private void UpdateReflection(Camera3D observer, float delta, float planeHeight)
    {
        const float WaveCrossingBandMeters = 2.0f;
        if (_weatherBlend.Y <= 0.0f || !GodotObject.IsInstanceValid(observer))
        {
            _mirror.Disable(_water);
            return;
        }
        var eye = observer.GetCameraTransform().Origin;
        var eyeXz = new Vector2(eye.X, eye.Z);
        if (Mathf.Abs(eye.Y - planeHeight) < WaveCrossingBandMeters && eye.Y <= SampleHeight(eyeXz))
        {
            _mirror.Disable(_water);
            return;
        }
        if (_dryGround.CoversView(observer))
        {
            _mirror.SuspendBehindGround(_water, delta);
            return;
        }
        _mirror.UpdateFrom(observer, _water, _weatherBlend.Y, planeHeight);
    }

    public void SetSheltered(bool inside)
    {
        _sheltered = inside;
    }

    public void SetAirVelocity(Vector2 velocity)
    {
        if (!velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(velocity));
        float speed = velocity.Length();
        _water.SetShaderParameter("sea_wind_speed_mps", speed);
        if (speed > 0) _windHeading = velocity / speed;
        _targetRippleGain = Mathf.Min(speed / AirConditions.FairSpeed, 1) *
            Mathf.Lerp(1, 1.4f, Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, speed));
        _oceanFft.SetAirVelocity(velocity);
        _localWaves.SetAirVelocity(velocity);
        ((ShaderMaterial)_spindrift.ProcessMaterial).SetShaderParameter("air_velocity", velocity);
        _surf.SetAirVelocity(velocity);
    }

    private void UpdateFoamWind(float seconds)
    {
        var whitecap = HorizontalWind.TurnToward(_whitecapHeading, _windHeading, seconds, WhitecapTurnSeconds);
        var drift = HorizontalWind.TurnToward(_foamDriftHeading, _windHeading, seconds, FoamDriftTurnSeconds);
        if (whitecap == _whitecapHeading && drift == _foamDriftHeading) return;
        _whitecapHeading = whitecap;
        _foamDriftHeading = drift;
        _water.SetShaderParameter("ocean_wind", whitecap);
        _water.SetShaderParameter("foam_drift_heading", drift);
        _shelf?.SetShaderParameter("ocean_wind", whitecap);
        _fronts.SetWindHeading(whitecap);
        _foam.SetWindHeadings(whitecap, drift);
    }

    internal void SetCrestRainRate(float mmPerHour)
    {
        if (!float.IsFinite(mmPerHour) || mmPerHour < 0) throw new ArgumentOutOfRangeException(nameof(mmPerHour));
        if (_crestRainRate == mmPerHour) return;
        _crestRainRate = mmPerHour;
        var material = (ShaderMaterial)_spindrift.ProcessMaterial;
        material.SetShaderParameter("driving_rain", Mathf.SmoothStep(0, RainWater.ReferenceRainRate, mmPerHour));
    }

    private void UpdateRipples(float delta)
    {
        if (_ripplesBound && _rippleTurn >= 1 && _rippleTo.IsEqualApprox(_windHeading) && _rippleGain == _targetRippleGain)
            return;
        if (_rippleTurn >= 1 && !_rippleTo.IsEqualApprox(_windHeading))
        {
            _rippleFrom = _rippleTo;
            _rippleTo = _windHeading;
            _rippleTurn = 0;
        }
        _rippleTurn = Mathf.Min(1, _rippleTurn + delta / RippleTurnSeconds);
        _rippleGain = Mathf.Lerp(_targetRippleGain, _rippleGain, Mathf.Exp(-delta / RippleTurnSeconds));
        if (Mathf.IsEqualApprox(_rippleGain, _targetRippleGain)) _rippleGain = _targetRippleGain;
        var headings = new Vector4(_rippleFrom.X, _rippleFrom.Y, _rippleTo.X, _rippleTo.Y);
        float blend = Mathf.SmoothStep(0, 1, _rippleTurn);
        _water.SetShaderParameter("ripple_headings", headings);
        _water.SetShaderParameter("ripple_blend", blend);
        _shelf?.SetShaderParameter("ripple_headings", headings);
        _shelf?.SetShaderParameter("ripple_blend", blend);
        _water.SetShaderParameter("ripple_gain", _rippleGain);
        _ripplesBound = true;
    }

    public void UpdateScattering(DirectionalLight3D sun, Godot.Environment atmosphere)
    {
        var color = sun.LightColor.SrgbToLinear();
        var irradiance = new Vector4(color.R, color.G, color.B, 0.0f) * (sun.Visible ? sun.LightEnergy : 0.0f);
        irradiance.W = atmosphere.AmbientLightEnergy;
        var sky = atmosphere.AmbientLightColor.SrgbToLinear();
        var skyFill = new Vector3(sky.R, sky.G, sky.B) * irradiance.W;
        _water.SetShaderParameter("sea_sky_fill", skyFill);
        _shelf?.SetShaderParameter("shelf_sky_irradiance", skyFill);
        _surf.SetSkyFill(skyFill);
        _spindrift.SetInstanceShaderParameter("spray_sky_fill", skyFill);
        _water.SetShaderParameter("sea_scatter_to_sun", sun.GlobalBasis.Z.Normalized());
        _water.SetShaderParameter("sea_scatter_irradiance", irradiance);
    }

    private void UpdateDisplacementFields(float frameSeconds, float environmentSeconds, float waveSeconds)
    {
        _waveScale = _oceanFft.AdvanceField(_waveClock, environmentSeconds, _weatherBlend, StormWaveScale, DeadCalmWaveScale);
        _water.SetShaderParameter("wave_scale", _waveScale);
        AdvanceWaveShelter(frameSeconds, waveSeconds);
        _localWaves.UpdateField(_waveClock, _weatherBlend);
        _localWaves.BindTo(_water);
        UpdateShelfLighting();
    }

    internal void AdvanceWaveShelter(float realDeltaSeconds, float waveDeltaSeconds)
    {
        _water.SetShaderParameter("shore_wave_heading", _oceanFft.SwellHeading);
        _shelterUpdates.Advance(realDeltaSeconds, waveDeltaSeconds, OffshoreRiseMeters, _oceanFft.SwellHeading, _oceanFft.SwellPeakM);
        _oceanFft.BindTo(_water);
        if (_shelf != null) _oceanFft.BindTo(_shelf);
    }

    public float SampleHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite())
            throw new InvalidOperationException("Surface coordinates must be finite.");
        FindWaveSource(worldXz, out float height);
        return MeanHeightAt(worldXz) + height + _localWaves.HeightAt(worldXz);
    }

    public DriftWater SampleDrift(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        var source = FindWaveSource(worldXz, out float wave);
        float span = GridInterval(Mathf.Max(Mathf.Abs(source.X), Mathf.Abs(source.Y)));
        var orbital = Xz(_oceanFft.SampleOrbitalVelocity(source, span)) * (_choppiness * Mathf.Lerp(1, CalmClockRate, _weatherBlend.Y));
        var current = ShoalCurrent.At(worldXz, _foamDriftHeading, _waveClock, _weatherBlend.X) * (1 - _weatherBlend.Y);
        return new(MeanHeightAt(worldXz) + wave + _localWaves.HeightAt(worldXz), orbital + current);
    }

    private Vector2 FindWaveSource(Vector2 worldXz, out float height)
    {
        var source = worldXz;
        var bestSource = source;
        height = 0f;
        var bestError = float.PositiveInfinity;
        // The buoy supplies a displaced position. Solve the horizontal orbital motion before reading elevation.
        for (int step = 0; step < MaxInverseSteps; step++)
        {
            var wave = SampleFft(source);
            var orbit = _choppiness * new Vector2(wave.X, wave.Z);
            var residual = source + orbit - worldXz;
            var error = residual.LengthSquared();
            if (error < bestError)
            {
                bestSource = source;
                height = wave.Y;
                bestError = error;
            }
            if (error <= WaterlinePrecisionM * WaterlinePrecisionM)
                break;
            source -= step < FixedPointSteps ? residual : InverseStep(source, orbit, residual);
        }
        return bestSource;
    }

    // The visible interface is the displaced PlaneMesh triangles, even between FFT sample locations.
    internal float SampleRenderedHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        var source = FindWaveSource(worldXz, out _);
        var grid = new Vector2(SignedGridParameter(source.X), SignedGridParameter(source.Y));
        var cell = (Vector2I)((grid + Vector2.One) * GridHalfIntervals).Floor();
        for (int step = 0; step < MaxInverseSteps; step++)
        {
            Vector3 left = GridVertex(cell + Vector2I.Down), right = GridVertex(cell + Vector2I.Right);
            Vector2 diagonal = Xz(right - left);
            bool lower = diagonal.Cross(worldXz - Xz(left)) <= 0;
            Vector3 corner = GridVertex(lower ? cell : cell + Vector2I.One);
            Vector2 a = Xz(left - corner), b = Xz(right - corner), p = worldXz - Xz(corner);
            float determinant = a.Cross(b);
            if (Mathf.IsZeroApprox(determinant)) throw new InvalidOperationException("Degenerate ocean grid triangle.");
            float u = p.Cross(b) / determinant, v = a.Cross(p) / determinant;
            if (u >= -0.00001f && v >= -0.00001f)
                return corner.Y + u * (left.Y - corner.Y) + v * (right.Y - corner.Y);
            // Horizontal orbital displacement can put the visible point in the neighbouring grid cell.
            cell += lower ? (u < v ? Vector2I.Up : Vector2I.Left) : (u < v ? Vector2I.Right : Vector2I.Down);
        }
        throw new InvalidOperationException($"Cannot locate ocean grid triangle at {worldXz}.");
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    private float SignedGridParameter(float position) => Mathf.Sign(position) * GridParameter(Mathf.Abs(position));

    private Vector3 GridVertex(Vector2I index)
    {
        Vector2 uv = (Vector2)index / GridHalfIntervals - Vector2.One;
        var source = new Vector2(Mathf.Sign(uv.X) * GridRadius(Mathf.Abs(uv.X)), Mathf.Sign(uv.Y) * GridRadius(Mathf.Abs(uv.Y)));
        float span = GridDerivative(Mathf.Max(Mathf.Abs(uv.X), Mathf.Abs(uv.Y))) / GridHalfIntervals;
        var wave = _oceanFft.SampleDisplacement(source, span);
        var xz = source + _choppiness * Xz(wave);
        return new Vector3(xz.X, wave.Y + MeanHeightAt(xz) + _localWaves.HeightAt(xz), xz.Y);
    }

    private Vector3 SampleFft(Vector2 source)
    {
        var span = GridInterval(Mathf.Max(Mathf.Abs(source.X), Mathf.Abs(source.Y)));
        return _oceanFft.SampleDisplacement(source, span);
    }

    private Vector2 InverseStep(Vector2 source, Vector2 orbit, Vector2 residual)
    {
        var along = SampleFft(source + Vector2.Right * OrbitDifferenceM);
        var across = SampleFft(source + Vector2.Down * OrbitDifferenceM);
        var dx = Vector2.Right + (_choppiness * new Vector2(along.X, along.Z) - orbit) / OrbitDifferenceM;
        var dz = Vector2.Down + (_choppiness * new Vector2(across.X, across.Z) - orbit) / OrbitDifferenceM;
        var area = dx.Cross(dz);
        if (area < MinResolvableJacobian)
            return residual * 0.65f;
        return (new Vector2(residual.Cross(dz), dx.Cross(residual)) / area).LimitLength(MaxNewtonStepM);
    }

    private float GridInterval(float radius) => GridDerivative(GridParameter(radius)) / GridHalfIntervals;

    private float GridParameter(float radius)
    {
        var lower = 0.0f;
        var upper = Mathf.Min(1.0f, radius / InnerGridScale);
        for (int step = 0; step < GridBracketSteps; step++)
        {
            var middle = (lower + upper) * 0.5f;
            if (GridRadius(middle) < radius)
            {
                lower = middle;
            }
            else
            {
                upper = middle;
            }
        }
        var u = (lower + upper) * 0.5f;
        for (int step = 0; step < GridNewtonSteps; step++)
        {
            u -= (GridRadius(u) - radius) / GridDerivative(u);
        }
        return u;
    }

    private float GridRadius(float u)
    {
        return u * (InnerGridScale + ShelfGridScale * u * u + HorizonGridScale * Mathf.Pow(u, HorizonStretchPower));
    }

    private float GridDerivative(float u)
    {
        return InnerGridScale + 3.0f * ShelfGridScale * u * u + (HorizonStretchPower + 1) * HorizonGridScale * Mathf.Pow(u, HorizonStretchPower);
    }
}
