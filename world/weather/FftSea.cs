using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SampleLanes = System.Numerics.Vector4;

public enum SwellDomainSize { Meters384 = 384, Meters512 = 512 }

[Tool]
public partial class FftSea : Node
{
    public const int Side = FftSeaSpectrum.Resolution;
    public const SwellDomainSize DefaultSwellDomain = SwellDomainSize.Meters512;
    private const float WindDomainMeters = 80f;
    public static readonly Vector2 DomainM = new((int)DefaultSwellDomain, WindDomainMeters);
    public static readonly Vector2 PeakLengthM = new Vector2(76.8f, 10.0f);
    public static readonly Vector2 DetailDomainM = new(24f, 8f);
    public static readonly Vector2 DetailPeakLengthM = new(4f, 1.4f);
    public static readonly Vector2 DetailGainRatio = new(0.24f, 0.08f);
    public const int LongSeed = 51893;
    public const int ShortSeed = 74017;
    private const int ChopSeed = 39829;
    private const int RippleSeed = 92173;
    internal const int CascadeCount = 4;
    private const int FirstWindTile = 1;
    private static readonly float CombinedWindRmsRatio = Mathf.Sqrt(1f + DetailGainRatio.LengthSquared());
    private readonly record struct WindBand(FftSeaSpectrum.Band Kind, float Domain, float Peak, float RmsRatio, int Seed);
    private static WindBand[] CreateWindBands(DetailSeaBandSettings chop, DetailSeaBandSettings ripple) =>
    [
        new(FftSeaSpectrum.Band.LocalWindSea, DomainM.Y, PeakLengthM.Y, 1f, ShortSeed),
        new(FftSeaSpectrum.Band.WindChop, chop.DomainMeters == 0f ? DetailDomainM.X : chop.DomainMeters,
            chop.PeakWavelengthMeters == 0f ? DetailPeakLengthM.X : chop.PeakWavelengthMeters, DetailGainRatio.X, ChopSeed),
        new(FftSeaSpectrum.Band.WindRipple, ripple.DomainMeters == 0f ? DetailDomainM.Y : ripple.DomainMeters,
            ripple.PeakWavelengthMeters == 0f ? DetailPeakLengthM.Y : ripple.PeakWavelengthMeters, DetailGainRatio.Y, RippleSeed)
    ];
    public const float SnapshotHz = 12.0f;
    public static readonly Vector2 FairRmsM = new Vector2(0.65f, 0.22f);
    public static readonly Vector2 StormRmsM = new Vector2(1.88f, 0.34f);
    public const float StormSwellPeakM = 108.0f;
    private static readonly Vector2 SeaBuildSeconds = new(8.5f, 1.2f);
    private static readonly Vector2 SeaDecaySeconds = new(24.0f, 2.8f);
    private const float WindSeaOnsetMps = 1.2f;
    private const float ResidualWindPowerSeconds = 12f;
    public const float NominalStormScale = 2.75f;
    public static readonly Vector2 ResolvedStep = new Vector2(1.2f, 2.8f);
    private SwellDomainSize _swellDomain = DefaultSwellDomain;
    private float _swellCellsPerMeter;
    private DetailSeaBandSettings _chopSettings = DetailSeaBandSettings.Chop;
    private DetailSeaBandSettings _rippleSettings = DetailSeaBandSettings.Ripple;
    private SnapshotClock _snapshotClock;
    private WindBand[] _windBands = CreateWindBands(DetailSeaBandSettings.Chop, DetailSeaBandSettings.Ripple);
    private Vector4 _bandContributions = Vector4.One;
    private Vector2 _horizontalOrbitScale = Vector2.One;
    private float _windRmsRatio = CombinedWindRmsRatio;
    public Vector2 ActiveDomainM => new((int)_swellDomain, WindDomainMeters);
    internal Vector4 DetailScaleM => new(_windBands[1].Domain, _windBands[2].Domain, _windBands[1].Peak, _windBands[2].Peak);
    [Export]
    public SwellDomainSize SwellDomain
    {
        get => _swellDomain;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_spectra != null && value != _swellDomain)
                throw new InvalidOperationException("Select the swell domain before initializing the FFT grid.");
            _swellDomain = value;
        }
    }
    internal void ConfigureDetailSpectra(DetailSeaBandSettings chop, DetailSeaBandSettings ripple, float repeatSeconds,
        Vector2 backgroundShortSwellRms = default)
    {
        if (_spectra != null) throw new InvalidOperationException("Configure the spectral sea before setting up its grids.");
        if (!float.IsFinite(repeatSeconds) || repeatSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(repeatSeconds));
        var clock = new SnapshotClock(repeatSeconds);
        if (!float.IsFinite(clock.Rate)) throw new ArgumentOutOfRangeException(nameof(repeatSeconds), "The snapshot interval is too short.");
        if (!backgroundShortSwellRms.IsFinite() || backgroundShortSwellRms != backgroundShortSwellRms.Abs())
            throw new ArgumentOutOfRangeException(nameof(backgroundShortSwellRms));
        chop.Validate();
        ripple.Validate();
        _windBands = CreateWindBands(chop, ripple);
        _chopSettings = chop;
        _rippleSettings = ripple;
        _stillAirShortRms = backgroundShortSwellRms;
        _snapshotClock = clock;
    }

    internal void SetBandContributions(Vector4 gains, Vector2? horizontalOrbitScale = null)
    {
        if (_spectra != null) throw new InvalidOperationException("Configure band contributions before initializing the FFT.");
        if (!gains.IsFinite() || gains.X < 0 || gains.Y < 0 || gains.Z < 0 || gains.W < 0)
            throw new ArgumentOutOfRangeException(nameof(gains));
        var orbit = horizontalOrbitScale ?? Vector2.One;
        if (!orbit.IsFinite() || orbit.X < 0f || orbit.Y < 0f)
            throw new ArgumentOutOfRangeException(nameof(horizontalOrbitScale));
        _bandContributions = gains;
        _horizontalOrbitScale = orbit;
        _windRmsRatio = new Vector3(gains.Y, gains.Z * DetailGainRatio.X, gains.W * DetailGainRatio.Y).Length();
    }
    private static class Uniform
    {
        internal static readonly StringName FftField = "fft_sea_field";
        internal static readonly StringName SnapshotInterpolation = "fft_snapshot_timing";
        internal static readonly StringName FftGains = "fft_sea_gains";
        internal static readonly StringName BandContributions = "fft_band_contributions";
        internal static readonly StringName DisplacementBound = "fft_displacement_bound";
        internal static readonly StringName Domain = "fft_domain_m";
        internal static readonly StringName DetailScale = "fft_detail_scale_m";
        internal static readonly StringName DetailRms = "fft_detail_rms_m";
        internal static readonly StringName CrossSeaPrimary = "cross_sea_primary";
        internal static readonly StringName CrossSeaSecondary = "cross_sea_secondary";
        internal static readonly StringName CrossShelterBlend = "cross_shelter_blend";
        internal static readonly StringName CrossShelterField = "cross_shelter_field";
        internal static readonly StringName SwellPeak = "fft_swell_peak_m";
        internal static readonly StringName WindSlopeCovariance = "fft_wind_slope_covariance";
        internal static readonly StringName ChopSlopeCovariance = "fft_chop_slope_covariance";
        internal static readonly StringName SwellShelterDomain = "swell_shelter_domain";
        internal static readonly StringName SwellShelterBlend = "swell_shelter_blend";
        internal static readonly StringName SwellShelterField = "swell_shelter_field";
    }

    private const int AtlasTiles = 2 * CascadeCount;
    private const int InterpolationAndForecastSlots = 3;
    private const int MaximumLowerTick = int.MaxValue - (InterpolationAndForecastSlots - 1);
    private const int AtlasRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile * AtlasTiles;
    private enum SnapshotTiming { Eager, OnPublication }
    private readonly byte[] _uploadPixels = new byte[Side * AtlasRows * sizeof(float) * 4];
    private readonly Frame[] _slots = new Frame[InterpolationAndForecastSlots];
    private Image _uploadImage;
    private FftSeaSpectrum[] _spectra;
    private OffshoreSwellHistory _swell;
    private OffshoreSwellState _initialSwell;
    private OffshoreSwellState? _prescribedSwell, _absoluteSwell;
    internal OffshoreSwellState TargetSwell => _prescribedSwell ?? _initialSwell;
    private SwellShelterField _shelter;
    internal CrossSea CrossSeaPreview { get; } = new();
    internal SpecialSea Events { get; } = new();
    internal SwellShelterField CrossingShelter { get; set; }
    private readonly WindSeaHistory[] _windHistories = new WindSeaHistory[CascadeCount - FirstWindTile];
    private Vector2 _windHeading;
    private float? _windSpeed;
    private SnapshotTick _lastWindTick;
    private int _nextSlot;
    private float _windVarianceM2;
    private bool _liveWind;
    private sealed class Tile(FftSeaSpectrum spectrum, float contribution, Vector2 orbit, bool measureSlopes)
    {
        private readonly Vector4 _componentGain = contribution * new Vector4(orbit.X, 1f, orbit.Y, 1f);
        private readonly FftSeaSpectrum.SnapshotBuffer _buffer = new();
        public Vector4 DisplacementBounds { get; private set; }
        public Task Calculation { get; private set; } = Task.CompletedTask;
        public Vector4[] Seeds { get; } = new Vector4[spectrum.ModeCount];
        public Vector3 SlopeMoment { get; private set; }

        public void Schedule(double seconds, float storm, bool useSeeds, float swellFraction = 0f)
        {
            // Contributions are fixed for the lifetime of the grid. Disabled tiles start and remain empty.
            if (_componentGain.Y == 0f) return;
            Calculation = Task.Run(() => Calculate(seconds, storm, useSeeds, swellFraction));
        }

        public Vector4[] Samples => _buffer.Samples;

        private void Calculate(double seconds, float storm, bool useSeeds, float swellFraction)
        {
            spectrum.WriteSnapshot(seconds, storm, useSeeds ? Seeds : null, _buffer, swellFraction);
            if (measureSlopes) SlopeMoment = OpticalSlopeMoment(Samples);
            ApplyGainAndMeasureBounds();
        }

        private void ApplyGainAndMeasureBounds()
        {
            // Publish the culling bounds with the snapshot so the main thread only reads the result.
            var samples = Samples.AsSpan();
            var displacement = samples[..(Side * Side)];
            var maximum = Vector4.Zero;
            for (int i = 0; i < displacement.Length; i++)
            {
                var value = displacement[i] * _componentGain;
                displacement[i] = value;
                maximum = maximum.Max(new Vector4(Mathf.Abs(value.X), Mathf.Abs(value.Y), Mathf.Abs(value.Z), value.Y));
            }
            DisplacementBounds = maximum;
            if (_componentGain == Vector4.One) return;
            for (int i = displacement.Length; i < samples.Length; i++) samples[i] *= _componentGain;
        }
    }

    private sealed class Frame
    {
        private bool _prepared, _liveWind;
        private double _phaseSeconds;
        private Vector2 _shortSwellFractions;
        public SnapshotTick Tick { get; private set; }
        public Vector2 Weather { get; private set; }
        public Vector2 SwellAxis { get; private set; }
        public float SwellPeak { get; private set; }
        public Tile[] Tiles { get; } = new Tile[CascadeCount];
        public Tile Swell => Tiles[0];

        public Frame(FftSeaSpectrum[] spectra, Vector4 contributions, Vector2 orbit)
        {
            for (int i = 0; i < Tiles.Length; i++)
                Tiles[i] = new Tile(spectra[i], contributions[i], orbit, i == FirstWindTile || i == FirstWindTile + 1);
        }

        public void Prepare(SnapshotTick tick, double phaseSeconds, Vector2 weather, Vector2 swellAxis, float swellPeak,
            bool liveWind, Vector2 shortSwellFractions, SnapshotTiming timing)
        {
            Tick = tick;
            _phaseSeconds = phaseSeconds;
            Weather = weather;
            SwellAxis = swellAxis;
            SwellPeak = swellPeak;
            _prepared = true;
            _liveWind = liveWind;
            _shortSwellFractions = shortSwellFractions;
            if (timing == SnapshotTiming.Eager) StartPreparedBands();
        }

        public void StartPreparedBands()
        {
            if (!_prepared) return;
            _prepared = false;
            Swell.Schedule(_phaseSeconds, Weather.X, true);
            Tiles[FirstWindTile].Schedule(_phaseSeconds, Weather.Y, _liveWind);
            for (int i = 0; i < 2; i++)
                Tiles[FirstWindTile + 1 + i].Schedule(_phaseSeconds, Weather.Y, _liveWind, _shortSwellFractions[i]);
        }

        public void Join()
        {
            foreach (var tile in Tiles) tile.Calculation.GetAwaiter().GetResult();
        }
    }

    private Frame _lower;
    private Frame _upper;
    private Frame _future;
    private bool _hasPublishedPair;
    private bool _skippedForecastLastAdvance;
    internal ulong ShoreSamplingVersion { get; private set; }
    private ImageTexture _atlas;
    internal ImageTexture PublishedAtlas => _atlas
        ?? throw new InvalidOperationException("The FFT sea has no published atlas.");
    internal Vector2 PublishedTiming
    {
        get
        {
            RequirePublishedPair();
            return new(_mix, _snapshotClock.IntervalSeconds);
        }
    }
    internal ulong AtlasRevision { get; private set; }
    private float _mix = 0.0f;
    private Vector2 _spectralWeather;
    private double _forcingClock;
    private Vector2 _forcingTarget;
    private double _secondsPerWaveSecond;
    private float _previousCalm;
    internal Vector2 BandWeather => _spectralWeather;
    internal float IncomingSwellRmsMeters => _swell.RmsAt(0f);
    internal Vector2 RmsMeters => CrossSeaPreview.CombinedRms(new(_gains.X * _bandContributions.X, ShortSurfaceRms()));
    internal static Vector2 FairCombinedRmsM => FairRmsM * new Vector2(1f, CombinedWindRmsRatio);

    internal float PublishedCrestBound() => PublishedBounds().W;

    internal Vector3 PublishedDisplacementBound()
    {
        var bounds = PublishedBounds();
        return new Vector3(bounds.X, bounds.Y, bounds.Z);
    }

    // Convex spatial and temporal interpolation stay inside the component bounds of the two endpoint grids.
    private Vector4 PublishedBounds()
    {
        RequirePublishedPair();
        var gains = CrossSeaPreview.Background(_gains);
        var bounds = TileBounds(0) * gains.X;
        var shortGains = ShortSurfaceGains();
        for (int i = 0; i < _windBands.Length; i++)
            bounds += TileBounds(FirstWindTile + i) * shortGains[i];
        return bounds + CrossingBounds(CrossSeaPreview.Heading, CrossSeaPreview.Primary.W)
            + CrossingBounds(CrossSeaPreview.CrossingHeading, CrossSeaPreview.Crossing.W);
    }

    private Vector4 TileBounds(int tile) => _lower.Tiles[tile].DisplacementBounds.Max(_upper.Tiles[tile].DisplacementBounds);

    private static Vector4 CrossingBounds(Vector2 heading, float amplitude) =>
        amplitude * new Vector4(Mathf.Abs(heading.X), 1f, Mathf.Abs(heading.Y), 1f);
    internal float SwellPeakM => Mathf.Lerp(_lower.SwellPeak, _upper.SwellPeak, _mix);
    internal Vector2 IncidentHeading => CrossSeaPreview.Blend > 0 ? CrossSeaPreview.Heading : SwellHeading;
    internal Vector2 SwellHeading
    {
        get
        {
            RequirePublishedPair();
            return _lower.SwellAxis.Rotated(_lower.SwellAxis.AngleTo(_upper.SwellAxis) * _mix).Normalized();
        }
    }
    private Vector2 _gains = FairRmsM;

    public void Setup(Vector2 windDirection) => Setup(windDirection, null, OffshoreSwellState.Fair);

    internal void Setup(Vector2 windDirection, SwellShelterField shelter, OffshoreSwellState initialSwell)
    {
        if (!(windDirection.IsFinite() && windDirection.LengthSquared() > 0.0f))
            throw new InvalidOperationException("Ocean spectra require a wind direction.");
        ShoreSamplingVersion++;
        _hasPublishedPair = false;
        DrainSlots();
        Array.Clear(_slots);
        _nextSlot = 0;
        Events.Clear();
        Events.Advance(0, 0);
        _shelter = shelter;
        var wind = windDirection.Normalized();
        BuildSpectra(wind, initialSwell);
        InitializeWind(wind);
        _spectralWeather = Vector2.Zero;
        _previousCalm = 0.0f;
        SetForcing(0.0f, Vector2.Zero, 0.0f);
        _lower = Request(default);
        _upper = Request(_snapshotClock.Next(default));
        _skippedForecastLastAdvance = false;
        Publish(SnapshotTiming.Eager);
        _mix = 0.0f;
        _gains = new(initialSwell.RmsMeters, FairRmsM.Y);
        UpdateShortSwell(0f, 0f);
    }

    private void BuildSpectra(Vector2 wind, OffshoreSwellState initial)
    {
        initial.Validate();
        var plan = new FftSeaTransform(Side);
        var domains = ActiveDomainM;
        _swellCellsPerMeter = Side / domains.X;
        _spectra = new FftSeaSpectrum[CascadeCount];
        _spectra[0] = FftSeaSpectrum.CreateOffshore(plan, domains.X, LongSeed, _snapshotClock.Period);
        _initialSwell = initial;
        _prescribedSwell = _absoluteSwell = null;
        _swell = new(_spectra[0], initial);
        for (int i = 0; i < _windBands.Length; i++)
        {
            var band = _windBands[i];
            DetailSeaBandSettings? settings = band.Kind switch
            {
                FftSeaSpectrum.Band.WindChop => _chopSettings,
                FftSeaSpectrum.Band.WindRipple => _rippleSettings,
                _ => null
            };
            var spectrum = new FftSeaSpectrum(plan, band.Domain, band.Peak, wind, band.Seed,
                band: band.Kind, detailSettings: settings, repeatSeconds: _snapshotClock.Period);
            if (i > 0 && _stillAirShortRms[i - 1] > 0f) spectrum.PrepareBackgroundShortSwell(band.Domain, band.Peak, band.Seed);
            _spectra[FirstWindTile + i] = spectrum;
            _windHistories[i] = new(spectrum, wind, band.Peak);
        }
        InitializeSlopeVariation(plan, _spectra[0], _initialSwell);
    }

    private void InitializeWind(Vector2 wind)
    {
        _windHeading = wind;
        _windSpeed = null;
        _lastWindTick = default;
        _liveWind = false;
        _windVarianceM2 = FairRmsM.Y * FairRmsM.Y;
        _shortSwellFractions = Vector2.Zero;
        _breezeAlignment = 0f;
    }

    internal void SetOffshoreSwell(OffshoreSwellState target)
    {
        RequirePublishedPair();
        target.Validate();
        if (_prescribedSwell == target) return;
        _prescribedSwell = target;
        _absoluteSwell = null;
        if (_previousCalm < 1f) _swell.SetTarget(target);
    }

    public override void _ExitTree() => DrainSlots();

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) Events?.Dispose();
    }

    internal void SetAirVelocity(Vector2 velocity)
    {
        if (!velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(velocity));
        _windSpeed = velocity.Length();
        if (_windSpeed > 0) _windHeading = velocity.Normalized();
    }

    public void UpdateField(double clock, Vector2 weather, float waveScale)
    {
        ValidateUpdate(clock, weather);
        if (!(float.IsFinite(waveScale) && waveScale >= 0.0f))
            throw new InvalidOperationException("Sea amplitude must be finite and nonnegative.");
        ShoreSamplingVersion++;
        bool fullCalm = weather.Y >= 1f;
        bool enteredCalm = fullCalm && _previousCalm < 1f;
        float strength = fullCalm ? 0f : Mathf.SmoothStep(0.0f, 1.0f, weather.X);
        SetForcing(clock, Vector2.One * strength, 0.0f);
        _spectralWeather = Vector2.One * strength;
        _previousCalm = weather.Y;
        var target = fullCalm ? _initialSwell : _prescribedSwell ?? _initialSwell.BlendTo(OffshoreSwellState.Storm, strength);
        bool refresh = enteredCalm || _absoluteSwell != target || _liveWind || _lower.Weather != _spectralWeather
            || _upper.Weather != _spectralWeather || _future.Weather != _spectralWeather;
        if (enteredCalm)
        {
            ResetWindHistories();
            _windVarianceM2 = 0f;
        }
        if (_absoluteSwell != target) _swell.Reset(target);
        _absoluteSwell = target;
        _gains = waveScale * FairRmsM.Lerp(StormRmsM / NominalStormScale, strength);
        if (!fullCalm && _prescribedSwell.HasValue) _gains.X = waveScale * target.RmsMeters / Mathf.Lerp(1, NominalStormScale, strength);
        _liveWind = false;
        UpdateShortSwell(weather.Y, 0f);
        PublishAt(clock, refresh);
        Events.Advance((float)clock, weather.Y);
        if (CrossSeaPreview.Blend > 0) CrossSeaPreview.Publish(clock, _gains.X * _bandContributions.X, weather.Y);
    }

    public float AdvanceField(double clock, float deltaSeconds, Vector2 weather, float stormScale, float deadCalmScale,
        float regionalStormSwellWeight = 0f)
    {
        ValidateUpdate(clock, weather);
        if (!(float.IsFinite(deltaSeconds) && deltaSeconds >= 0.0f))
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (!(float.IsFinite(stormScale) && stormScale > 0.0f))
            throw new ArgumentOutOfRangeException(nameof(stormScale));
        if (!(float.IsFinite(deadCalmScale) && deadCalmScale >= 0.0f))
            throw new ArgumentOutOfRangeException(nameof(deadCalmScale));
        if (!float.IsFinite(regionalStormSwellWeight) || regionalStormSwellWeight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(regionalStormSwellWeight));
        ShoreSamplingVersion++;
        _liveWind = _windSpeed.HasValue;
        // Anomalous frames contain only the flattened wind shape. Restore the ordinary mixture before raising its metre gains.
        bool resumeShortSwell = _liveWind && _stillAirShortRms != Vector2.Zero && _previousCalm >= 1f && weather.Y < 1f;
        bool discardForecast = weather.Y >= 1f && _previousCalm < 1f || _absoluteSwell.HasValue && _previousCalm >= 1f;
        AdvanceIncomingSwell(deltaSeconds, weather.Y);
        UpdateWeatherHistory(clock, deltaSeconds, weather, stormScale);
        _gains = SurfaceRms(stormScale, regionalStormSwellWeight).Lerp(FairRmsM * deadCalmScale, weather.Y);
        UpdateShortSwell(weather.Y, deltaSeconds);
        PublishAt(clock, discardForecast || resumeShortSwell);
        Events.Advance((float)clock, weather.Y);
        if (CrossSeaPreview.Requested || CrossSeaPreview.Blend > 0)
            CrossSeaPreview.Advance(clock, deltaSeconds, SwellHeading, _gains.X * _bandContributions.X, weather.Y);
        return RmsMeters.Length() / FairCombinedRmsM.Length();
    }

    private void AdvanceIncomingSwell(float elapsed, float calm)
    {
        if (calm >= 1f)
        {
            _windVarianceM2 = 0f;
            if (_previousCalm < 1f || _absoluteSwell.HasValue)
            {
                _swell.Reset(_initialSwell);
                ResetWindHistories();
            }
        }
        else
        {
            if (_previousCalm >= 1f) ResetWindHistories();
            if (_previousCalm >= 1f || _absoluteSwell.HasValue) _swell.SetTarget(TargetSwell);
            _swell.Advance(elapsed);
        }
        _absoluteSwell = null;
    }

    private void ResetWindHistories()
    {
        foreach (var history in _windHistories) history.Reset(_windHeading, 0f);
    }

    private Vector2 SurfaceRms(float stormScale, float regionalStormSwellWeight)
    {
        float scale = stormScale / NominalStormScale;
        float swell = _swell.RmsAt(0) * Mathf.Lerp(1f, scale, _spectralWeather.X);
        if (swell > 0f && regionalStormSwellWeight > 0f)
            swell = Mathf.Lerp(swell, Mathf.Max(swell, OffshoreSwellState.Storm.RmsMeters * scale), regionalStormSwellWeight);
        float windVariance = _liveWind ? _windVarianceM2 : WindVariance(_spectralWeather.Y, scale);
        return new(swell, Mathf.Sqrt(windVariance));
    }

    private static float WindVariance(float stormWeight, float scale) =>
        Mathf.Lerp(FairRmsM.Y * FairRmsM.Y, Mathf.Pow(StormRmsM.Y * scale, 2), stormWeight);

    private void UpdateWeatherHistory(double clock, float elapsed, Vector2 weather, float stormScale)
    {
        float storm = Mathf.SmoothStep(0.0f, 1.0f, weather.X);
        float chop = _windSpeed is float speed ? Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, speed) : storm;
        var target = (1.0f - weather.Y) * new Vector2(storm, chop);
        SetForcing(clock, target, elapsed);
        _spectralWeather = AdvanceBands(_spectralWeather, target, elapsed);
        if (_windSpeed is float localSpeed)
        {
            float gain = Mathf.SmoothStep(WindSeaOnsetMps, AirConditions.FairSpeed, localSpeed)
                * Mathf.Max(1, Mathf.Sqrt(localSpeed / AirConditions.GaleSpeed));
            float targetVariance = WindVariance(target.Y, stormScale / NominalStormScale) * gain * gain;
            float response = targetVariance > _windVarianceM2 ? SeaBuildSeconds.Y : ResidualWindPowerSeconds;
            _windVarianceM2 = weather.Y >= 1f ? 0f : Mathf.Lerp(targetVariance, _windVarianceM2, Mathf.Exp(-elapsed / response));
        }
        // The anomaly erases the incoming sea as it flattens it. On leaving, no hidden storm energy resurfaces.
        if (weather.Y > _previousCalm)
            _spectralWeather *= (1.0f - weather.Y) / (1.0f - _previousCalm);
        _previousCalm = weather.Y;
    }

    private static Vector2 AdvanceBands(Vector2 current, Vector2 target, float elapsed)
    {
        if (elapsed == 0.0f)
            return current;
        var swellTime = target.X > current.X ? SeaBuildSeconds.X : SeaDecaySeconds.X;
        var windTime = target.Y > current.Y ? SeaBuildSeconds.Y : SeaDecaySeconds.Y;
        // Integrating band energy independently lets the local wind drop while remote swell still arrives.
        var persistence = new Vector2(Mathf.Exp(-elapsed / swellTime), Mathf.Exp(-elapsed / windTime));
        return target + (current - target) * persistence;
    }

    private void SetForcing(double clock, Vector2 target, float elapsed)
    {
        _secondsPerWaveSecond = clock > _forcingClock ? elapsed / (clock - _forcingClock) : 0d;
        _forcingClock = clock;
        _forcingTarget = target;
    }

    internal static bool SupportsClock(double clock) =>
        double.IsFinite(clock) && clock >= 0d && clock * SnapshotHz < MaximumLowerTick + 1d;

    private void ValidateUpdate(double clock, Vector2 weather)
    {
        RequirePublishedPair();
        if (!SupportsClock(clock))
            throw new ArgumentOutOfRangeException(nameof(clock));
        if (!(weather.IsFinite() && weather == weather.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Weather weights must lie in [0, 1].");
    }

    private void PublishAt(double clock, bool resetFrames)
    {
        var tick = _snapshotClock.LowerAt(clock);
        if (resetFrames || tick != _lower.Tick)
            MoveTo(tick, resetFrames);
        else
            _skippedForecastLastAdvance = false;
        _mix = _snapshotClock.Blend(clock, tick);
    }

    private void MoveTo(SnapshotTick tick, bool resetFrames)
    {
        // A failed worker or upload must never expose a partially overwritten pair to scene queries.
        _hasPublishedPair = false;
        try
        {
            var timing = ForecastTiming(tick, resetFrames);
            SelectPair(tick, resetFrames);
            Publish(timing);
        }
        finally
        {
            if (!_hasPublishedPair) DrainSlots();
        }
    }

    private SnapshotTiming ForecastTiming(SnapshotTick tick, bool resetFrames)
    {
        bool skipped = !resetFrames && tick.IsAfter(_future.Tick);
        // An isolated late frame should keep the next forecast ready for normal interpolation.
        var timing = skipped && _skippedForecastLastAdvance ? SnapshotTiming.OnPublication : SnapshotTiming.Eager;
        _skippedForecastLastAdvance = skipped;
        return timing;
    }

    private void SelectPair(SnapshotTick tick, bool resetFrames)
    {
        if (!resetFrames && tick == _upper.Tick)
        {
            _lower = _upper;
            _upper = _future;
        }
        else if (!resetFrames && tick == _future.Tick)
        {
            _lower = _future;
            _upper = Request(_snapshotClock.Next(tick));
        }
        else
        {
            // A seek or hitch goes directly to absolute spectral phase, without replaying missed transforms.
            _future.Join();
            _lower = Request(tick);
            _upper = Request(_snapshotClock.Next(tick));
        }
    }

    private void Publish(SnapshotTiming forecast)
    {
        _lower.StartPreparedBands();
        _upper.StartPreparedBands();
        _lower.Join();
        _upper.Join();
        int offset = 0;
        foreach (var tile in _lower.Tiles) CopyTile(tile, ref offset);
        foreach (var tile in _upper.Tiles) CopyTile(tile, ref offset);
        if (_atlas == null)
        {
            _uploadImage = Image.CreateFromData(Side, AtlasRows, false, Image.Format.Rgbaf, _uploadPixels);
            _atlas = ImageTexture.CreateFromImage(_uploadImage);
        }
        else
        {
            _uploadImage.SetData(Side, AtlasRows, false, Image.Format.Rgbaf, _uploadPixels);
            _atlas.Update(_uploadImage);
        }
        _future = Request(_snapshotClock.Next(_upper.Tick), forecast);
        _hasPublishedPair = true;
        AtlasRevision++;
    }

    private void CopyTile(Tile tile, ref int offset)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(tile.Samples.AsSpan());
        bytes.CopyTo(_uploadPixels.AsSpan(offset));
        offset += bytes.Length;
    }

    private Frame Request(SnapshotTick tick, SnapshotTiming timing = SnapshotTiming.Eager)
    {
        float clockOffset = (float)((_snapshotClock.AbsoluteSeconds(tick) - _forcingClock) * _secondsPerWaveSecond);
        float lead = Mathf.Max(0.0f, clockOffset);
        var weather = lead > 0.0f ? AdvanceBands(_spectralWeather, _forcingTarget, lead) : _spectralWeather;
        float elapsed = (float)(_snapshotClock.Elapsed(_lastWindTick, tick) * _secondsPerWaveSecond);
        _lastWindTick = tick;
        // Reserving lower, upper and forecast in publication order keeps all three buffers distinct across a loop seam.
        var slot = _slots[_nextSlot] ??= new Frame(_spectra, _bandContributions, _horizontalOrbitScale);
        _nextSlot = (_nextSlot + 1) % _slots.Length;
        slot.Join();
        // Wind history depends on reservation order even when a skipped tick never needs its transforms.
        _swell.WriteSeeds(clockOffset, slot.Swell.Seeds);
        if (_liveWind) WriteWindSeeds(slot, weather.Y, elapsed);
        slot.Prepare(tick, _snapshotClock.PhaseSeconds(tick), weather, _swell.HeadingAt(clockOffset),
            _swell.PeakLengthAt(clockOffset), _liveWind, _shortSwellFractions, timing);
        return slot;
    }

    private void WriteWindSeeds(Frame frame, float weather, float elapsed)
    {
        for (int i = 0; i < _windBands.Length; i++)
        {
            var seeds = frame.Tiles[FirstWindTile + i].Seeds;
            bool growingDetail = i > 0 && _stillAirShortRms[i - 1] > 0f && _windSpeed > 0f && _previousCalm < 1f;
            if (_windSpeed > WindSeaOnsetMps || growingDetail)
                _windHistories[i].Advance(_windHeading, weather, elapsed, seeds,
                    _windBands[i].Kind == FftSeaSpectrum.Band.LocalWindSea ? null : _windSpeed);
            else _windHistories[i].WriteResidual(seeds);
        }
    }

    private void DrainSlots()
    {
        var pending = new List<Task>();
        foreach (var slot in _slots)
        {
            if (slot == null) continue;
            foreach (var tile in slot.Tiles) pending.Add(tile.Calculation);
        }
        // Setup and teardown must also drain a partially scheduled frame if another tile failed.
        var drain = Task.WhenAll(pending);
        try { drain.GetAwaiter().GetResult(); }
        finally
        {
            if (!drain.IsCompletedSuccessfully)
            {
                ShoreSamplingVersion++;
                _hasPublishedPair = false;
                Array.Clear(_slots);
            }
        }
    }

    private void RequirePublishedPair()
    {
        if (!_hasPublishedPair)
            throw new InvalidOperationException("The FFT sea requires a successfully published snapshot pair.");
    }

    public void BindTo(ShaderMaterial material)
    {
        BindLongSurface(material);
        material.SetShaderParameter(Uniform.DetailScale, DetailScaleM);
        material.SetShaderParameter(Uniform.DetailRms, _detailRms * CrossSeaPreview.ShortWaveGain);
        material.SetShaderParameter(Uniform.BandContributions, _bandContributions);
        material.SetShaderParameter(Uniform.DisplacementBound, PublishedDisplacementBound());
        BindSlopeVariation(material);
        material.SetShaderParameter(Uniform.SwellPeak, SwellPeakM);
    }

    internal void BindLongSurface(ShaderMaterial material)
    {
        RequirePublishedPair();
        material.SetShaderParameter(Uniform.FftField, _atlas);
        material.SetShaderParameter(Uniform.Domain, ActiveDomainM);
        Events.BindTo(material);
        material.SetShaderParameter(Uniform.SnapshotInterpolation, PublishedTiming);
        material.SetShaderParameter(Uniform.FftGains, CrossSeaPreview.Background(_gains));
        material.SetShaderParameter(Uniform.CrossSeaPrimary, CrossSeaPreview.Primary);
        material.SetShaderParameter(Uniform.CrossSeaSecondary, CrossSeaPreview.Crossing);
        material.SetShaderParameter(Uniform.CrossShelterBlend, CrossingShelter?.Blend ?? 1f);
        if (material.GetShaderParameter(Uniform.CrossShelterField).AsGodotObject() != CrossingShelter?.Texture)
            material.SetShaderParameter(Uniform.CrossShelterField, CrossingShelter?.Texture);
        material.SetShaderParameter(Uniform.SwellShelterDomain, _shelter?.Domain ?? Vector4.Zero);
        material.SetShaderParameter(Uniform.SwellShelterBlend, _shelter?.Blend ?? 1f);
        if (_shelter != null && material.GetShaderParameter(Uniform.SwellShelterField).AsGodotObject() != _shelter.Texture)
            material.SetShaderParameter(Uniform.SwellShelterField, _shelter.Texture);
    }

    internal void BindSurfaceSlopeCovariance(ShaderMaterial material)
    {
        material.SetShaderParameter(Uniform.WindSlopeCovariance, OpticalSlopeCovariance(FirstWindTile));
        material.SetShaderParameter(Uniform.ChopSlopeCovariance, OpticalSlopeCovariance(FirstWindTile + 1));
    }

    private static Vector3 OpticalSlopeMoment(Vector4[] samples)
    {
        const int layer = FftSeaSpectrum.LayerSamples;
        var moment = Vector3.Zero;
        for (int i = 0; i < Side * Side; i++)
        {
            float x = samples[layer + i].Y, z = samples[2 * layer + i].Y;
            moment += new Vector3(x * x, x * z, z * z);
        }
        return moment;
    }

    private Vector3 OpticalSlopeCovariance(int band)
    {
        var moment = _lower.Tiles[band].SlopeMoment.Lerp(_upper.Tiles[band].SlopeMoment, _mix);
        float mean = 0.5f * (moment.X + moment.Z);
        var isotropic = new Vector3(1f, 0f, 1f);
        if (mean <= 0f) return isotropic;
        float major = mean + float.Hypot(0.5f * (moment.X - moment.Z), moment.Y);
        // Keep finite directional spread even when a snapshot is dominated by a single wave train.
        const float CrossAxisFloor = 0.16f;
        return isotropic * CrossAxisFloor + moment * ((1f - CrossAxisFloor) / major);
    }

    public Vector3 SampleDisplacement(Vector2 source, float gridSpan) => SampleDisplacement(source, gridSpan, 1f);

    internal Vector3 SampleDisplacement(Vector2 source, float gridSpan, float windFrequency, Vector3 shortDamping = default)
    {
        ValidateSample(source, gridSpan);
        if (Events.Mask == 0) return SampleBands(source, gridSpan, false, windFrequency, shortDamping);
        var wave = Events.Sample(source, withVelocity: false);
        return wave.Gain == 0 ? wave.Offset : SampleBands(source, gridSpan, false, windFrequency, shortDamping) * wave.Gain + wave.Offset;
    }

    internal Vector3 SampleOrbitalVelocity(Vector2 source, float gridSpan, float windFrequency = 1f, Vector3 shortDamping = default)
    {
        ValidateSample(source, gridSpan);
        if (Events.Mask == 0) return SampleBands(source, gridSpan, true, windFrequency, shortDamping);
        var wave = Events.Sample(source);
        var rate = wave.Velocity;
        if (wave.Gain != 0) rate += SampleBands(source, gridSpan, true, windFrequency, shortDamping) * wave.Gain;
        if (wave.GainRate != 0) rate += SampleBands(source, gridSpan, false, windFrequency, shortDamping) * wave.GainRate;
        return rate;
    }

    private void ValidateSample(Vector2 source, float gridSpan)
    {
        RequirePublishedPair();
        if (!(source.IsFinite() && float.IsFinite(gridSpan) && gridSpan >= 0.0f))
            throw new InvalidOperationException("Invalid FFT surface sample.");
    }

    private Vector3 SampleBands(Vector2 source, float gridSpan, bool derivative, float windFrequency, Vector3 shortDamping)
    {
        if (CrossSeaPreview.Blend > 0) return SampleCrossSea(source, gridSpan, derivative, windFrequency, shortDamping);
        float transmission = _shelter?.TransmissionAt(source) ?? 1f;
        var swell = SampleTile(0, source, _swellCellsPerMeter, _gains.X * Resolved(gridSpan, SwellPeakM) * transmission, derivative);
        var xyz = AddWindBands(swell, source * windFrequency, gridSpan * windFrequency, derivative, shortDamping);
        return new Vector3(xyz.X, xyz.Y, xyz.Z);
    }

    private Vector3 SampleCrossSea(Vector2 source, float span, bool velocity, float windFrequency, Vector3 shortDamping)
    {
        var background = CrossSeaPreview.Background(_gains);
        float incident = _shelter?.TransmissionAt(source) ?? 1f;
        // The open sea has no crossing shelter field, matching the shader's white default sampler.
        float transverse = CrossingShelter?.TransmissionAt(source) ?? 1f;
        var main = CrossSea.Sample(CrossSeaPreview.Primary, CrossSeaPreview.Heading, source,
            incident * Resolved(span, CrossSea.PrimaryLength), velocity);
        var crossing = CrossSea.Sample(CrossSeaPreview.Crossing, CrossSeaPreview.CrossingHeading, source,
            transverse * Resolved(span, CrossSea.CrossingLength), velocity);
        var swell = SampleTile(0, source, _swellCellsPerMeter, background.X * incident * Resolved(span, SwellPeakM), velocity);
        var backgroundWaves = AddWindBands(swell, source * windFrequency, span * windFrequency, velocity, shortDamping);
        return main + crossing + new Vector3(backgroundWaves.X, backgroundWaves.Y, backgroundWaves.Z);
    }

    private Vector4 AddWindBands(Vector4 sum, Vector2 source, float span, bool velocity, Vector3 shortDamping)
    {
        var rms = ShortSurfaceGains();
        for (int i = 0; i < _windBands.Length; i++)
        {
            var band = _windBands[i];
            float gain = rms[i] * Resolved(span, band.Peak) * (1f - shortDamping[i]);
            sum += SampleTile(FirstWindTile + i, source, Side / band.Domain, gain, velocity);
        }
        return sum;
    }

    private Vector4 SampleTile(int tile, Vector2 source, float cellsPerMeter, float gain, bool velocity) =>
        gain == 0f || _bandContributions[tile] == 0f ? Vector4.Zero : SampleCascade(_lower.Tiles[tile].Samples, _upper.Tiles[tile].Samples,
            source, cellsPerMeter, velocity) * gain;

    private Vector4 SampleCascade(Vector4[] lower, Vector4[] upper, Vector2 source, float cellsPerMeter, bool derivative)
    {
        const int wrap = Side - 1;
        var grid = source * cellsPerMeter;
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        int x = cell.X & wrap, nextX = (x + 1) & wrap;
        int z = cell.Y & wrap;
        int row = z * Side, nextRow = ((z + 1) & wrap) * Side;
        float weight = derivative ? _snapshotClock.Rate : _mix;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var a = SampleCorner(lower, upper, row + x, weight, derivative);
            var b = SampleCorner(lower, upper, row + nextX, weight, derivative);
            var c = SampleCorner(lower, upper, nextRow + x, weight, derivative);
            var d = SampleCorner(lower, upper, nextRow + nextX, weight, derivative);
            var value = BlendSamples(BlendSamples(a, b, uv.X), BlendSamples(c, d, uv.X), uv.Y);
            return Unsafe.BitCast<SampleLanes, Vector4>(value);
        }
        Vector4 Read(int i) => derivative ? (upper[i] - lower[i]) * weight : lower[i].Lerp(upper[i], weight);
        var near = Read(row + x).Lerp(Read(row + nextX), uv.X);
        var far = Read(nextRow + x).Lerp(Read(nextRow + nextX), uv.X);
        return near.Lerp(far, uv.Y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SampleLanes SampleCorner(Vector4[] lower, Vector4[] upper, int index, float weight, bool derivative)
    {
        var earlier = Unsafe.BitCast<Vector4, SampleLanes>(lower[index]);
        var later = Unsafe.BitCast<Vector4, SampleLanes>(upper[index]);
        return derivative ? (later - earlier) * weight : BlendSamples(earlier, later, weight);
    }

    // Godot rounds from + (to - from) * fraction independently for each component.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SampleLanes BlendSamples(SampleLanes from, SampleLanes to, float fraction) =>
        from + (to - from) * fraction;

    private float Resolved(float span, float wavelength)
    {
        return 1.0f - Mathf.SmoothStep(ResolvedStep.X, ResolvedStep.Y, span * Mathf.Tau / wavelength);
    }
}
