using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class CrestFrontTest : AsyncSceneTest
{
    private const float FrameS = 1.0f / 30.0f;
    private const int FrameCount = 180;
    private readonly Camera3D _camera = new() { Position = new Vector3(-72, 5, 12) };
    private readonly FftSea _fft = new();
    private CrestFronts _fronts;
    private ShaderMaterial _water;
    private float _maxGrowth, _maxLateral, _peakCoverage;
    private int _maxCount;
    private readonly Dictionary<int, (Vector2 Position, float HalfLength)> _births = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Crest geometry and mask readback require a graphics device.");
        SetupSurvey();
        for (int frame = 1; frame <= FrameCount; frame++)
        {
            Advance(frame * FrameS);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ReadFronts(frame % 20 == 0);
        }
        CheckReset();
        GD.Print($"Crest fronts: concurrent={_maxCount}, growth={_maxGrowth:F2} m, lateral={_maxLateral:F2} m, mask={_peakCoverage:F3}");
        if (_maxCount < 3 || _maxGrowth < 1.0f || _maxLateral < 0.30f || _peakCoverage < 0.35f)
            throw new InvalidOperationException("Real FFT crests must propagate along part of a ridge and write their foam/spindrift source.");
        Quit();
    }

    private void SetupSurvey()
    {
        var bed = new CoastalBathymetry();
        _fronts = GD.Load<PackedScene>("res://world/weather/crest_fronts.tscn").Instantiate<CrestFronts>();
        _water = (ShaderMaterial)GD.Load<ShaderMaterial>("res://world/weather/swell_spectrum.tres").Duplicate();
        var wind = ((Vector2)_water.GetShaderParameter("ocean_wind")).Normalized();
        Root.AddChild(_camera);
        Root.AddChild(_fft);
        Root.AddChild(_fronts);
        _fft.Setup(wind);
        _water.SetShaderParameter("squall", 1.0f);
        _water.SetShaderParameter("coastal_bed", bed.Texture);
        _fronts.Setup(wind, 0.8f, _water, bed);
    }

    private void Advance(float clock)
    {
        _fft.UpdateField(clock, Vector2.Right, FftSea.NominalStormScale);
        _fft.BindTo(_water);
        _water.SetShaderParameter("wave_clock", clock);
        _water.SetShaderParameter("wave_scale", FftSea.NominalStormScale);
        _fronts.UpdateFronts(_camera, clock, Vector2.Right, FftSea.NominalStormScale, _fft, _water);
    }

    private void ReadFronts(bool readField)
    {
        var mesh = _fronts.Multimesh;
        _maxCount = Math.Max(_maxCount, mesh.VisibleInstanceCount);
        using var image = readField ? ((Texture2D)_water.GetShaderParameter("crest_front_field")).GetImage() : null;
        for (int index = 0; index < mesh.VisibleInstanceCount; index++)
        {
            Color eventData = mesh.GetInstanceCustomData(index);
            var frame = mesh.GetInstanceTransform(index);
            if (frame.Basis.X.Length() > CrestSegment.MaximumRollingHalfLengthM + Mathf.Epsilon)
                throw new InvalidOperationException("Spent whitewater must not keep overturning along the entire spent ridge.");
            var center = new Vector2(frame.Origin.X, frame.Origin.Z);
            int id = Mathf.RoundToInt(eventData.B * 65536);
            _births.TryAdd(id, (center, frame.Basis.X.Length()));
            var first = _births[id];
            _maxGrowth = Mathf.Max(_maxGrowth, frame.Basis.X.Length() - first.HalfLength);
            _maxLateral = Mathf.Max(_maxLateral, Mathf.Abs((center - first.Position).Dot(new Vector2(frame.Basis.X.X, frame.Basis.X.Z).Normalized())));
            if (readField) ReadSource(image, center);
        }
    }

    private void ReadSource(Image image, Vector2 center)
    {
        Vector4 domain = (Vector4)_water.GetShaderParameter("crest_front_domain");
        Vector2 uv = (center - new Vector2(domain.X, domain.Y)) * domain.Z + Vector2.One * 0.5f;
        Vector2I pixel = ((Vector2I)(uv * image.GetWidth()).Floor()).Clamp(Vector2I.Zero, image.GetSize() - Vector2I.One);
        _peakCoverage = Mathf.Max(_peakCoverage, image.GetPixelv(pixel).R);
    }

    private void CheckReset()
    {
        _fronts.UpdateFronts(_camera, FrameCount * FrameS, Vector2.Down, 0.009f, _fft, _water);
        if (_fronts.Multimesh.VisibleInstanceCount != 0 || ((Vector4)_water.GetShaderParameter("crest_front_domain")).W != 0.0f)
            throw new InvalidOperationException("Calm must retire every lip and front source.");
        _camera.Position += Vector3.Right * 180;
        Advance(FrameCount * FrameS + FrameS);
        if (_fronts.Multimesh.VisibleInstanceCount != 0)
            throw new InvalidOperationException("A new observer survey must start with unbroken water.");
    }
}
