using Godot;
using System;
using System.Threading.Tasks;

[Tool]
public partial class FftSea : Node
{
    public const int Side = FftSeaSpectrum.Resolution;
    public static readonly Vector2 DomainM = new Vector2(384.0f, 80.0f);
    public static readonly Vector2 PeakLengthM = new Vector2(76.8f, 10.0f);
    public const int LongSeed = 51893;
    public const int ShortSeed = 74017;
    public const float ShortSeaAngle = 0.21f;
    public const float SnapshotHz = 12.0f;
    public static readonly Vector2 FairRmsM = new Vector2(0.65f, 0.22f);
    public static readonly Vector2 StormRmsM = new Vector2(1.88f, 0.34f);
    public const float StormSwellPeakM = 108.0f;
    private const float AbruptSpectrumChange = 0.18f;
    public const float NominalStormScale = 2.75f;
    public static readonly Vector2 ResolvedStep = new Vector2(1.2f, 2.8f);
    private const int AtlasTiles = 4;
    private const int AtlasRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile * AtlasTiles;
    private readonly byte[] _uploadPixels = new byte[Side * AtlasRows * sizeof(float) * 4];
    private Image _uploadImage;
    private FftSeaSpectrum _long;
    private FftSeaSpectrum _short;
    private sealed class Tile
    {
        private readonly Task<Vector4[]> _calculation;

        public Tile(FftSeaSpectrum spectrum, float seconds, float storm = 0.0f)
        {
            _calculation = Task.Run(() => spectrum.Snapshot(seconds, storm));
        }

        public Vector4[] Samples => _calculation.GetAwaiter().GetResult();
    }

    private sealed class Frame
    {
        public int Tick { get; }
        public Tile Swell { get; }
        public Tile Chop { get; }

        public Frame(int tick, FftSeaSpectrum swell, FftSeaSpectrum chop, float storm)
        {
            Tick = tick;
            float seconds = tick / SnapshotHz;
            Swell = new Tile(swell, seconds, storm);
            Chop = new Tile(chop, seconds);
        }

        public void Join()
        {
            _ = Swell.Samples;
            _ = Chop.Samples;
        }
    }

    private Frame _lower;
    private Frame _upper;
    private Frame _future;
    private ImageTexture _atlas;
    private Vector2 _times = Vector2.Zero;
    private float _mix = 0.0f;
    private float _spectralWeather;
    private float SwellPeakM => Mathf.Lerp(PeakLengthM.X, StormSwellPeakM, _spectralWeather);
    private Vector2 _gains = FairRmsM;

    public void Setup(Vector2 windDirection)
    {
        if (!(windDirection.IsFinite() && windDirection.LengthSquared() > 0.0f))
            throw new InvalidOperationException("Ocean spectra require a wind direction.");
        JoinFuture();
        var wind = windDirection.Normalized();
        var plan = new FftSeaTransform(Side);
        _long = new FftSeaSpectrum(plan, DomainM.X, PeakLengthM.X, wind, LongSeed, StormSwellPeakM);
        _short = new FftSeaSpectrum(plan, DomainM.Y, PeakLengthM.Y, wind.Rotated(ShortSeaAngle), ShortSeed);
        _spectralWeather = 0.0f;
        _lower = Request(0);
        _upper = Request(1);
        Publish();
        _mix = 0.0f;
        _gains = FairRmsM;
    }

    public override void _ExitTree()
    {
        JoinFuture();
    }

    public void UpdateField(float clock, Vector2 weather, float waveScale)
    {
        if (_lower == null)
            throw new InvalidOperationException("Initialize the FFT sea before updating it.");
        if (!(float.IsFinite(clock) && clock >= 0.0f))
            throw new InvalidOperationException("Sea time must be finite and nonnegative.");
        if (!(float.IsFinite(waveScale) && waveScale >= 0.0f))
            throw new InvalidOperationException("Sea amplitude must be finite and nonnegative.");
        if (!(weather.IsFinite() && weather == weather.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Weather weights must lie in [0, 1].");
        var exactTick = clock * SnapshotHz;
        var tick = Mathf.FloorToInt(exactTick);
        float strength = Mathf.SmoothStep(0.0f, 1.0f, weather.X);
        bool weatherJump = Mathf.Abs(strength - _spectralWeather) > AbruptSpectrumChange;
        _spectralWeather = strength;
        if (weatherJump || tick != _lower.Tick)
            MoveTo(tick, weatherJump);
        _mix = exactTick - tick;
        _gains = waveScale * FairRmsM.Lerp(StormRmsM / NominalStormScale, strength);
    }

    private void MoveTo(int tick, bool weatherJump)
    {
        if (!weatherJump && tick == _upper.Tick)
        {
            _lower = _upper;
            _upper = _future;
        }
        else if (!weatherJump && tick == _future.Tick)
        {
            _lower = _future;
            _upper = Request(tick + 1);
        }
        else
        {
            // A seek or hitch goes directly to absolute spectral phase, without replaying missed transforms.
            JoinFuture();
            _lower = Request(tick);
            _upper = Request(tick + 1);
        }
        Publish();
    }

    private void Publish()
    {
        _lower.Join();
        _upper.Join();
        var tiles = new[] { _lower.Swell, _lower.Chop, _upper.Swell, _upper.Chop };
        int offset = 0;
        foreach (var tile in tiles)
        {
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(tile.Samples.AsSpan());
            bytes.CopyTo(_uploadPixels.AsSpan(offset));
            offset += bytes.Length;
        }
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
        _future = Request(_upper.Tick + 1);
    }

    private Frame Request(int tick)
    {
        return new Frame(tick, _long, _short, _spectralWeather);
    }

    private void JoinFuture()
    {
        if (_future != null)
        {
            _future.Join();
        }
    }

    public void BindTo(ShaderMaterial material)
    {
        if (_atlas == null)
            throw new InvalidOperationException("Initialize the FFT sea before binding its material.");
        material.SetShaderParameter("fft_sea_field", _atlas);
        material.SetShaderParameter("fft_sea_times", _times);
        material.SetShaderParameter("fft_sea_gains", _gains);
        material.SetShaderParameter("fft_swell_peak_m", SwellPeakM);
    }

    public Vector3 SampleDisplacement(Vector2 source, float gridSpan)
    {
        if (!(_lower != null && source.IsFinite() && float.IsFinite(gridSpan) && gridSpan >= 0.0f))
            throw new InvalidOperationException("Invalid FFT surface sample.");
        var swell = SampleCascade(_lower.Swell.Samples, _upper.Swell.Samples, source, DomainM.X);
        var chop = SampleCascade(_lower.Chop.Samples, _upper.Chop.Samples, source, DomainM.Y);
        var gains = new Vector2(Resolved(gridSpan, SwellPeakM), Resolved(gridSpan, PeakLengthM.Y)) * _gains;
        var xyz = swell * gains.X + chop * gains.Y;
        return new Vector3(xyz.X, xyz.Y, xyz.Z);
    }

    private Vector4 SampleCascade(Vector4[] lower, Vector4[] upper, Vector2 source, float domain)
    {
        var grid = source * (Side / domain);
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        var x = cell.X & Side - 1;
        var z = cell.Y & Side - 1;
        var nextX = x + 1 & Side - 1;
        var nextZ = z + 1 & Side - 1;
        var a = lower[z * Side + x].Lerp(upper[z * Side + x], _mix);
        var b = lower[z * Side + nextX].Lerp(upper[z * Side + nextX], _mix);
        var c = lower[nextZ * Side + x].Lerp(upper[nextZ * Side + x], _mix);
        var d = lower[nextZ * Side + nextX].Lerp(upper[nextZ * Side + nextX], _mix);
        return a.Lerp(b, uv.X).Lerp(c.Lerp(d, uv.X), uv.Y);
    }

    private float Resolved(float span, float wavelength)
    {
        return 1.0f - Mathf.SmoothStep(ResolvedStep.X, ResolvedStep.Y, span * Mathf.Tau / wavelength);
    }
}
