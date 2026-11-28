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
    public const int LongSeed = 51893;
    public const int ShortSeed = 74017;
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
    private Vector2 _cellsPerMeter;
    public Vector2 ActiveDomainM => new((int)_swellDomain, WindDomainMeters);
    [Export]
    public SwellDomainSize SwellDomain
    {
        get => _swellDomain;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_long != null && value != _swellDomain)
                throw new InvalidOperationException("Select the swell domain before initializing the FFT grid.");
            _swellDomain = value;
        }
    }
    private static class Uniform
    {
        internal static readonly StringName FftField = "fft_sea_field";
        internal static readonly StringName FftTimes = "fft_sea_times";
        internal static readonly StringName FftGains = "fft_sea_gains";
        internal static readonly StringName Domain = "fft_domain_m";
        internal static readonly StringName CrossSeaClock = "cross_sea_clock";
        internal static readonly StringName CrossSeaPrimary = "cross_sea_primary";
        internal static readonly StringName CrossSeaSecondary = "cross_sea_secondary";
        internal static readonly StringName CrossShelterBlend = "cross_shelter_blend";
        internal static readonly StringName CrossShelterField = "cross_shelter_field";
        internal static readonly StringName SwellPeak = "fft_swell_peak_m";
        internal static readonly StringName SwellShelterDomain = "swell_shelter_domain";
        internal static readonly StringName SwellShelterBlend = "swell_shelter_blend";
        internal static readonly StringName SwellShelterField = "swell_shelter_field";
    }

    private const int AtlasTiles = 4;
    private const int InterpolationAndForecastSlots = 3;
    private const int AtlasRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile * AtlasTiles;
    private enum SnapshotTiming { Eager, OnPublication }
    private readonly byte[] _uploadPixels = new byte[Side * AtlasRows * sizeof(float) * 4];
    private readonly Frame[] _slots = new Frame[InterpolationAndForecastSlots];
    private Image _uploadImage;
    private FftSeaSpectrum _long;
    private FftSeaSpectrum _short;
    private OffshoreSwellHistory _swell;
    private OffshoreSwellState _initialSwell;
    private OffshoreSwellState? _prescribedSwell, _absoluteSwell;
    internal OffshoreSwellState TargetSwell => _prescribedSwell ?? _initialSwell;
    private SwellShelterField _shelter;
    internal CrossSea CrossSeaPreview { get; } = new();
    internal SpecialSea Events { get; } = new();
    internal SwellShelterField CrossingShelter { get; set; }
    private WindSeaHistory _windHistory;
    private Vector2 _windHeading;
    private float? _windSpeed;
    private int _lastWindTick;
    private float _windVarianceM2;
    private bool _liveWind;
    private sealed class Tile
    {
        private readonly FftSeaSpectrum.SnapshotBuffer _buffer = new();
        private float? _highestSample;
        public Task Calculation { get; private set; } = Task.CompletedTask;

        public void Schedule(FftSeaSpectrum spectrum, float seconds, float storm, IReadOnlyList<Vector4> windSeeds = null)
        {
            _highestSample = null;
            Calculation = Task.Run(() => spectrum.WriteSnapshot(seconds, storm, windSeeds, _buffer));
        }

        public Vector4[] Samples => _buffer.Samples;

        public float HighestElevation()
        {
            if (_highestSample.HasValue) return _highestSample.Value;
            float peak = 0;
            for (int i = 0; i < Side * Side; i++) peak = Math.Max(peak, Samples[i].Y);
            _highestSample = peak;
            return peak;
        }
    }

    private sealed class Frame(int swellModes, int windModes)
    {
        private readonly record struct PreparedBands(FftSeaSpectrum Swell, FftSeaSpectrum Chop,
            Vector4[] SwellSeeds, Vector4[] WindSeeds);
        private PreparedBands? _prepared;
        public int Tick { get; private set; }
        public Vector2 Weather { get; private set; }
        public Vector2 SwellAxis { get; private set; }
        public float SwellPeak { get; private set; }
        public Tile Swell { get; } = new();
        public Tile Chop { get; } = new();
        public Vector4[] SwellSeeds { get; } = new Vector4[swellModes];
        public Vector4[] WindSeeds { get; } = new Vector4[windModes];

        public void Prepare(int tick, FftSeaSpectrum swell, FftSeaSpectrum chop, Vector2 weather, Vector2 swellAxis, float swellPeak,
            (Vector4[] Swell, Vector4[] Wind) seeds, SnapshotTiming timing)
        {
            Tick = tick;
            Weather = weather;
            SwellAxis = swellAxis;
            SwellPeak = swellPeak;
            _prepared = new(swell, chop, seeds.Swell, seeds.Wind);
            if (timing == SnapshotTiming.Eager) StartPreparedBands();
        }

        public void StartPreparedBands()
        {
            if (_prepared is not PreparedBands bands) return;
            float seconds = Tick / SnapshotHz;
            Swell.Schedule(bands.Swell, seconds, Weather.X, bands.SwellSeeds);
            Chop.Schedule(bands.Chop, seconds, Weather.Y, bands.WindSeeds);
            _prepared = null;
        }

        public void Join()
        {
            try { Swell.Calculation.GetAwaiter().GetResult(); }
            finally { Chop.Calculation.GetAwaiter().GetResult(); }
        }
    }

    private Frame _lower;
    private Frame _upper;
    private Frame _future;
    private bool _hasPublishedPair;
    private bool _skippedForecastLastAdvance;
    internal ulong ShoreSamplingVersion { get; private set; }
    private ImageTexture _atlas;
    private Vector2 _times = Vector2.Zero;
    private float _mix = 0.0f;
    private Vector2 _spectralWeather;
    private float _forcingClock;
    private Vector2 _forcingTarget;
    private float _secondsPerWaveSecond;
    private float _previousCalm;
    internal Vector2 BandWeather => _spectralWeather;
    internal Vector2 RmsMeters => CrossSeaPreview.CombinedRms(_gains);

    // Spatial filtering and snapshot interpolation cannot exceed either published tile's highest texel.
    internal float PublishedCrestBound()
    {
        var peaks = new Vector2(Math.Max(_lower.Swell.HighestElevation(), _upper.Swell.HighestElevation()),
            Math.Max(_lower.Chop.HighestElevation(), _upper.Chop.HighestElevation()));
        return peaks.Dot(CrossSeaPreview.Background(_gains)) + CrossSeaPreview.Primary.W + CrossSeaPreview.Crossing.W;
    }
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
        Events.Clear();
        Events.Advance(0, 0);
        _shelter = shelter;
        var wind = windDirection.Normalized();
        BuildSpectra(wind, initialSwell);
        InitializeWind(wind);
        _spectralWeather = Vector2.Zero;
        _previousCalm = 0.0f;
        SetForcing(0.0f, Vector2.Zero, 0.0f);
        _lower = Request(0);
        _upper = Request(1);
        _skippedForecastLastAdvance = false;
        Publish(SnapshotTiming.Eager);
        _mix = 0.0f;
        _gains = new(initialSwell.RmsMeters, FairRmsM.Y);
    }

    private void BuildSpectra(Vector2 wind, OffshoreSwellState initial)
    {
        initial.Validate();
        var plan = new FftSeaTransform(Side);
        var domains = ActiveDomainM;
        _cellsPerMeter = new(Side / domains.X, Side / domains.Y);
        _long = FftSeaSpectrum.CreateOffshore(plan, domains.X, LongSeed);
        _initialSwell = initial;
        _prescribedSwell = _absoluteSwell = null;
        _swell = new(_long, initial);
        _short = new FftSeaSpectrum(plan, domains.Y, PeakLengthM.Y, wind, ShortSeed, band: FftSeaSpectrum.Band.LocalWindSea);
    }

    private void InitializeWind(Vector2 wind)
    {
        _windHistory = new WindSeaHistory(_short, wind, PeakLengthM.Y);
        _windHeading = wind;
        _windSpeed = null;
        _lastWindTick = 0;
        _liveWind = false;
        _windVarianceM2 = FairRmsM.Y * FairRmsM.Y;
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

    public void UpdateField(float clock, Vector2 weather, float waveScale)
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
            _windHistory.Reset(_windHeading, 0f);
            _windVarianceM2 = 0f;
        }
        if (_absoluteSwell != target) _swell.Reset(target);
        _absoluteSwell = target;
        _gains = waveScale * FairRmsM.Lerp(StormRmsM / NominalStormScale, strength);
        if (!fullCalm && _prescribedSwell.HasValue) _gains.X = waveScale * target.RmsMeters / Mathf.Lerp(1, NominalStormScale, strength);
        _liveWind = false;
        PublishAt(clock, refresh);
        Events.Advance(clock, weather.Y);
        if (CrossSeaPreview.Blend > 0) CrossSeaPreview.Publish(clock, _gains.X, weather.Y);
    }

    public float AdvanceField(float clock, float deltaSeconds, Vector2 weather, float stormScale, float deadCalmScale)
    {
        ValidateUpdate(clock, weather);
        if (!(float.IsFinite(deltaSeconds) && deltaSeconds >= 0.0f))
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (!(float.IsFinite(stormScale) && stormScale > 0.0f))
            throw new ArgumentOutOfRangeException(nameof(stormScale));
        if (!(float.IsFinite(deadCalmScale) && deadCalmScale >= 0.0f))
            throw new ArgumentOutOfRangeException(nameof(deadCalmScale));
        ShoreSamplingVersion++;
        _liveWind = _windSpeed.HasValue;
        bool discardForecast = weather.Y >= 1f && _previousCalm < 1f || _absoluteSwell.HasValue && _previousCalm >= 1f;
        AdvanceIncomingSwell(deltaSeconds, weather.Y);
        UpdateWeatherHistory(clock, deltaSeconds, weather, stormScale);
        _gains = SurfaceRms(stormScale).Lerp(FairRmsM * deadCalmScale, weather.Y);
        PublishAt(clock, discardForecast);
        Events.Advance(clock, weather.Y);
        if (CrossSeaPreview.Requested || CrossSeaPreview.Blend > 0)
            CrossSeaPreview.Advance(clock, deltaSeconds, SwellHeading, _gains.X, weather.Y);
        return RmsMeters.Length() / FairRmsM.Length();
    }

    private void AdvanceIncomingSwell(float elapsed, float calm)
    {
        if (calm >= 1f)
        {
            _windVarianceM2 = 0f;
            if (_previousCalm < 1f || _absoluteSwell.HasValue)
            {
                _swell.Reset(_initialSwell);
                _windHistory.Reset(_windHeading, 0f);
            }
        }
        else
        {
            if (_previousCalm >= 1f) _windHistory.Reset(_windHeading, 0f);
            if (_previousCalm >= 1f || _absoluteSwell.HasValue) _swell.SetTarget(TargetSwell);
            _swell.Advance(elapsed);
        }
        _absoluteSwell = null;
    }

    private Vector2 SurfaceRms(float stormScale)
    {
        float scale = stormScale / NominalStormScale;
        float swell = _swell.RmsAt(0) * Mathf.Lerp(1f, scale, _spectralWeather.X);
        float windVariance = _liveWind ? _windVarianceM2 : WindVariance(_spectralWeather.Y, scale);
        return new(swell, Mathf.Sqrt(windVariance));
    }

    private static float WindVariance(float stormWeight, float scale) =>
        Mathf.Lerp(FairRmsM.Y * FairRmsM.Y, Mathf.Pow(StormRmsM.Y * scale, 2), stormWeight);

    private void UpdateWeatherHistory(float clock, float elapsed, Vector2 weather, float stormScale)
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

    private void SetForcing(float clock, Vector2 target, float elapsed)
    {
        _secondsPerWaveSecond = clock > _forcingClock ? elapsed / (clock - _forcingClock) : 0.0f;
        _forcingClock = clock;
        _forcingTarget = target;
    }

    private void ValidateUpdate(float clock, Vector2 weather)
    {
        RequirePublishedPair();
        if (!(float.IsFinite(clock) && clock >= 0.0f && clock < int.MaxValue / SnapshotHz - 1.0f))
            throw new ArgumentOutOfRangeException(nameof(clock));
        if (!(weather.IsFinite() && weather == weather.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Weather weights must lie in [0, 1].");
    }

    private void PublishAt(float clock, bool resetFrames)
    {
        var exactTick = clock * SnapshotHz;
        var tick = Mathf.FloorToInt(exactTick);
        if (resetFrames || tick != _lower.Tick)
            MoveTo(tick, resetFrames);
        else
            _skippedForecastLastAdvance = false;
        _mix = exactTick - tick;
    }

    private void MoveTo(int tick, bool resetFrames)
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

    private SnapshotTiming ForecastTiming(int tick, bool resetFrames)
    {
        bool skipped = !resetFrames && tick > _future.Tick;
        // An isolated late frame should keep the next forecast ready for normal interpolation.
        var timing = skipped && _skippedForecastLastAdvance ? SnapshotTiming.OnPublication : SnapshotTiming.Eager;
        _skippedForecastLastAdvance = skipped;
        return timing;
    }

    private void SelectPair(int tick, bool resetFrames)
    {
        if (!resetFrames && tick == _upper.Tick)
        {
            _lower = _upper;
            _upper = _future;
        }
        else if (!resetFrames && tick == _future.Tick)
        {
            _lower = _future;
            _upper = Request(tick + 1);
        }
        else
        {
            // A seek or hitch goes directly to absolute spectral phase, without replaying missed transforms.
            _future.Join();
            _lower = Request(tick);
            _upper = Request(tick + 1);
        }
    }

    private void Publish(SnapshotTiming forecast)
    {
        _lower.StartPreparedBands();
        _upper.StartPreparedBands();
        _lower.Join();
        _upper.Join();
        int offset = 0;
        CopyTile(_lower.Swell, ref offset);
        CopyTile(_lower.Chop, ref offset);
        CopyTile(_upper.Swell, ref offset);
        CopyTile(_upper.Chop, ref offset);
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
        _times = new Vector2((float)_lower.Tick / SnapshotHz, (float)_upper.Tick / SnapshotHz);
        _future = Request(_upper.Tick + 1, forecast);
        _hasPublishedPair = true;
    }

    private void CopyTile(Tile tile, ref int offset)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(tile.Samples.AsSpan());
        bytes.CopyTo(_uploadPixels.AsSpan(offset));
        offset += bytes.Length;
    }

    private Frame Request(int tick, SnapshotTiming timing = SnapshotTiming.Eager)
    {
        float clockOffset = (tick / SnapshotHz - _forcingClock) * _secondsPerWaveSecond;
        float lead = Mathf.Max(0.0f, clockOffset);
        var weather = lead > 0.0f ? AdvanceBands(_spectralWeather, _forcingTarget, lead) : _spectralWeather;
        float elapsed = Mathf.Max(0, tick - _lastWindTick) / SnapshotHz * _secondsPerWaveSecond;
        _lastWindTick = tick;
        // The interpolation pair and forecast are consecutive ticks, so their buffers never alias.
        int index = tick % _slots.Length;
        var slot = _slots[index] ??= new Frame(_long.ModeCount, _short.ModeCount);
        slot.Join();
        // Wind history depends on reservation order even when a skipped tick never needs its transforms.
        _swell.WriteSeeds(clockOffset, slot.SwellSeeds);
        if (_liveWind)
        {
            if (_windSpeed > WindSeaOnsetMps) _windHistory.Advance(_windHeading, weather.Y, elapsed, slot.WindSeeds);
            else _windHistory.WriteResidual(slot.WindSeeds);
        }
        slot.Prepare(tick, _long, _short, weather, _swell.HeadingAt(clockOffset), _swell.PeakLengthAt(clockOffset),
            (slot.SwellSeeds, _liveWind ? slot.WindSeeds : null), timing);
        return slot;
    }

    private void DrainSlots()
    {
        var pending = new List<Task>();
        foreach (var slot in _slots)
        {
            if (slot == null) continue;
            pending.Add(slot.Swell.Calculation);
            pending.Add(slot.Chop.Calculation);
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
        RequirePublishedPair();
        material.SetShaderParameter(Uniform.FftField, _atlas);
        material.SetShaderParameter(Uniform.Domain, ActiveDomainM);
        Events.BindTo(material);
        material.SetShaderParameter(Uniform.FftTimes, _times);
        material.SetShaderParameter(Uniform.FftGains, CrossSeaPreview.Background(_gains));
        material.SetShaderParameter(Uniform.CrossSeaClock, CrossSeaPreview.Clock);
        material.SetShaderParameter(Uniform.CrossSeaPrimary, CrossSeaPreview.Primary);
        material.SetShaderParameter(Uniform.CrossSeaSecondary, CrossSeaPreview.Crossing);
        material.SetShaderParameter(Uniform.CrossShelterBlend, CrossingShelter?.Blend ?? 1f);
        if (material.GetShaderParameter(Uniform.CrossShelterField).AsGodotObject() != CrossingShelter?.Texture)
            material.SetShaderParameter(Uniform.CrossShelterField, CrossingShelter?.Texture);
        material.SetShaderParameter(Uniform.SwellPeak, SwellPeakM);
        material.SetShaderParameter(Uniform.SwellShelterDomain, _shelter?.Domain ?? Vector4.Zero);
        material.SetShaderParameter(Uniform.SwellShelterBlend, _shelter?.Blend ?? 1f);
        if (_shelter != null && material.GetShaderParameter(Uniform.SwellShelterField).AsGodotObject() != _shelter.Texture)
            material.SetShaderParameter(Uniform.SwellShelterField, _shelter.Texture);
    }

    public Vector3 SampleDisplacement(Vector2 source, float gridSpan)
    {
        ValidateSample(source, gridSpan);
        if (Events.Mask == 0) return SampleBands(source, gridSpan, derivative: false);
        var wave = Events.Sample(source, withVelocity: false);
        return wave.Gain == 0 ? wave.Offset : SampleBands(source, gridSpan, derivative: false) * wave.Gain + wave.Offset;
    }

    internal Vector3 SampleOrbitalVelocity(Vector2 source, float gridSpan)
    {
        ValidateSample(source, gridSpan);
        if (Events.Mask == 0) return SampleBands(source, gridSpan, derivative: true);
        var wave = Events.Sample(source);
        var rate = wave.Velocity;
        if (wave.Gain != 0) rate += SampleBands(source, gridSpan, derivative: true) * wave.Gain;
        if (wave.GainRate != 0) rate += SampleBands(source, gridSpan, derivative: false) * wave.GainRate;
        return rate;
    }

    private void ValidateSample(Vector2 source, float gridSpan)
    {
        RequirePublishedPair();
        if (!(source.IsFinite() && float.IsFinite(gridSpan) && gridSpan >= 0.0f))
            throw new InvalidOperationException("Invalid FFT surface sample.");
    }

    private Vector3 SampleBands(Vector2 source, float gridSpan, bool derivative)
    {
        if (CrossSeaPreview.Blend > 0) return SampleCrossSea(source, gridSpan, derivative);
        var swell = SampleCascade(_lower.Swell.Samples, _upper.Swell.Samples, source, _cellsPerMeter.X, derivative);
        var chop = SampleCascade(_lower.Chop.Samples, _upper.Chop.Samples, source, _cellsPerMeter.Y, derivative);
        var gains = new Vector2(Resolved(gridSpan, SwellPeakM), Resolved(gridSpan, PeakLengthM.Y)) * _gains;
        float transmission = _shelter?.TransmissionAt(source) ?? 1f;
        var xyz = swell * (gains.X * transmission) + chop * gains.Y;
        return new Vector3(xyz.X, xyz.Y, xyz.Z);
    }

    private Vector3 SampleCrossSea(Vector2 source, float span, bool velocity)
    {
        var background = CrossSeaPreview.Background(_gains);
        float incident = _shelter?.TransmissionAt(source) ?? 1f;
        var main = CrossSea.Sample(CrossSeaPreview.Primary, CrossSeaPreview.Heading, source,
            incident * Resolved(span, CrossSea.PrimaryLength), velocity);
        var crossing = CrossSea.Sample(CrossSeaPreview.Crossing, CrossSeaPreview.CrossingHeading, source,
            CrossingShelter.TransmissionAt(source) * Resolved(span, CrossSea.CrossingLength), velocity);
        var chop = SampleCascade(_lower.Chop.Samples, _upper.Chop.Samples, source, _cellsPerMeter.Y, velocity)
            * (background.Y * Resolved(span, PeakLengthM.Y));
        if (background.X > 0)
            chop += SampleCascade(_lower.Swell.Samples, _upper.Swell.Samples, source, _cellsPerMeter.X, velocity)
                * (background.X * incident * Resolved(span, SwellPeakM));
        return main + crossing + new Vector3(chop.X, chop.Y, chop.Z);
    }

    private Vector4 SampleCascade(Vector4[] lower, Vector4[] upper, Vector2 source, float cellsPerMeter, bool derivative)
    {
        const int wrap = Side - 1;
        var grid = source * cellsPerMeter;
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        int x = cell.X & wrap, nextX = (x + 1) & wrap;
        int z = cell.Y & wrap;
        int row = z * Side, nextRow = ((z + 1) & wrap) * Side;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var a = SampleCorner(lower, upper, row + x, _mix, derivative);
            var b = SampleCorner(lower, upper, row + nextX, _mix, derivative);
            var c = SampleCorner(lower, upper, nextRow + x, _mix, derivative);
            var d = SampleCorner(lower, upper, nextRow + nextX, _mix, derivative);
            var value = BlendSamples(BlendSamples(a, b, uv.X), BlendSamples(c, d, uv.X), uv.Y);
            return Unsafe.BitCast<SampleLanes, Vector4>(value);
        }
        Vector4 Read(int i) => derivative ? (upper[i] - lower[i]) * SnapshotHz : lower[i].Lerp(upper[i], _mix);
        var near = Read(row + x).Lerp(Read(row + nextX), uv.X);
        var far = Read(nextRow + x).Lerp(Read(nextRow + nextX), uv.X);
        return near.Lerp(far, uv.Y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SampleLanes SampleCorner(Vector4[] lower, Vector4[] upper, int index, float fraction, bool derivative)
    {
        var earlier = Unsafe.BitCast<Vector4, SampleLanes>(lower[index]);
        var later = Unsafe.BitCast<Vector4, SampleLanes>(upper[index]);
        return derivative ? (later - earlier) * SnapshotHz : BlendSamples(earlier, later, fraction);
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
