using Godot;
using System;

[Tool]
public partial class WaveParticlesField : RefCounted
{
    // Leave a full fade band beyond the north cave mouth and the western wave-cut platform.
    public const int GridSize = 144;
    public const float CellMeters = 2.0f;
    public const float HalfDomainM = GridSize * CellMeters * 0.5f;
    public const float EdgeFadeM = 16.0f;
    public const float FullPacketDepthM = 2.5f;
    public const int ProfileIntervals = 48;
    public const float ProfileHalfIntervals = ProfileIntervals * 0.5f;
    public const int ProfilePadding = 1;
    public ImageTexture Texture;
    private float[] _previous = [];
    private float[] _next = [];
    private float[] _staging = [];
    private float[] _wetMask = [];
    private float[] _profile = [];
    private byte[] _uploadPixels;
    private Image _uploadImage;
    private readonly ShoreBreakerTrain _shoreBreakers = new();
    private readonly record struct BreakerFrame(double Seconds, float Tide, float Forcing, Vector2 Heading);
    private BreakerFrame _earlierBreak, _laterBreak, _preparedBreak;
    private ShoreBreakerChart _publishedChart;
    internal float PublishedHeightBound => Mathf.Max(_previousBound, _nextBound);
    private float _previousBound, _nextBound, _stagingBound;
    private bool _stagingMeasured;

    public WaveParticlesField()
    {
        _previous = new float[GridSize * GridSize];
        _next = new float[_previous.Length];
        _staging = new float[_previous.Length];
        _wetMask = new float[_previous.Length];
        _profile = new float[ProfileIntervals + 1 + 2 * ProfilePadding];
    }

    public void SurveyWetCells(CoastalBathymetry bed, float offshoreRiseMeters = 0)
    {
        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                var p = CellCenter(column, row);
                var edge = HalfDomainM - Mathf.Max(Mathf.Abs(p.X), Mathf.Abs(p.Y));
                var wet = Mathf.SmoothStep(0.0f, FullPacketDepthM, bed.DepthAt(p, offshoreRiseMeters));
                _wetMask[row * GridSize + column] = wet * Mathf.SmoothStep(CellMeters, EdgeFadeM, edge);
            }
        }
    }

    internal static Vector2 CellCenter(int column, int row) =>
        new((column + 0.5f) * CellMeters - HalfDomainM, (row + 0.5f) * CellMeters - HalfDomainM);

    internal void SurveyBreakers(CoastalBathymetry bed, float rise, WaveBarrierSegments barriers) =>
        _shoreBreakers.Survey(bed, rise, barriers);

    internal void AddShoreBreakers(double seconds, float tideLevel, float forcing, Vector2 heading = default)
    {
        _stagingMeasured = false;
        _preparedBreak = new(seconds, tideLevel, forcing, heading);
        _shoreBreakers.AddTo(_staging, seconds, tideLevel, forcing, heading);
    }

    internal int DrawBreakers(MultiMesh ribbons, CrestFrontField foam, Vector2 eye, float fraction, float gain) =>
        _publishedChart.Draw(ribbons, foam, eye, Mathf.Lerp(_earlierBreak.Seconds, _laterBreak.Seconds, fraction),
            Mathf.Lerp(_earlierBreak.Tide, _laterBreak.Tide, fraction),
            Mathf.Lerp(_earlierBreak.Forcing, _laterBreak.Forcing, fraction) * gain,
            _earlierBreak.Heading.Lerp(_laterBreak.Heading, fraction));

    internal void MeasureStagingEnvelope()
    {
        float bound = 0;
        foreach (float height in _staging) bound = Mathf.Max(bound, Mathf.Abs(height));
        _stagingBound = bound;
        _stagingMeasured = true;
    }

    public void PublishSnapshot()
    {
        if (!_stagingMeasured) MeasureStagingEnvelope();
        _stagingMeasured = false;
        _previousBound = _nextBound;
        _nextBound = _stagingBound;
        _earlierBreak = _laterBreak;
        _laterBreak = _preparedBreak;
        _publishedChart = _shoreBreakers.Chart;
        var recycled = _previous;
        _previous = _next;
        _next = _staging;
        _staging = recycled;
    }

    public void ClearVisible()
    {
        _earlierBreak = _earlierBreak with { Forcing = 0 };
        _laterBreak = _laterBreak with { Forcing = 0 };
        _previousBound = _nextBound = 0;
        Array.Clear(_previous);
        Array.Clear(_next);
    }

    public void Rasterize(Godot.Collections.Array<WaveParticlesRay> rays)
    {
        _stagingMeasured = false;
        Array.Clear(_staging);
        int count = rays.Count;
        for (int index = 0; index < count; index++)
            RasterizeRay(rays[index]);
    }

    internal void RasterizePackets(WaveParticlesRay[] rays)
    {
        _stagingMeasured = false;
        Array.Clear(_staging);
        foreach (var ray in rays)
            RasterizeRay(ray);
    }

    private void RasterizeRay(WaveParticlesRay ray)
    {
        if (!(ray.Age < ray.Lifetime && ray.Amplitude > 0.0f)) return;
        ReconstructProfile(ray);
        Accumulate(ray);
    }

    private void ReconstructProfile(WaveParticlesRay ray)
    {
        var waveNumbers = ray.WaveNumbers;
        var footprint = waveNumbers * (0.5f * CellMeters);
        var weights = WaveParticlesRay.SpectralWeights * CellAverage(footprint * ray.Heading.X) * CellAverage(footprint * ray.Heading.Y);
        var phaseStep = waveNumbers * (ray.AlongRadius / ProfileHalfIntervals);
        var angle = -waveNumbers * ray.AlongRadius - ray.Phases - ProfilePadding * phaseStep;
        for (int index = 0; index < _profile.Length; index++)
        {
            var modes = new Vector3(Mathf.Cos(angle.X), Mathf.Cos(angle.Y), Mathf.Cos(angle.Z));
            _profile[index] = ray.Amplitude * weights.Dot(modes);
            angle += phaseStep;
        }
    }

    private static Vector3 CellAverage(Vector3 halfPhase)
    {
        // Integrating across one cell suppresses near-Nyquist shoaling waves before they enter the shared height atlas.
        var x2 = halfPhase * halfPhase;
        return Vector3.One - x2 / 6.0f + x2 * x2 / 120.0f - x2 * x2 * x2 / 5040.0f;
    }

    private void Accumulate(WaveParticlesRay ray)
    {
        var along = Mathf.Pow(CellMeters / ray.AlongRadius, 2);
        var across = Mathf.Pow(CellMeters / ray.CrestRadius, 2);
        var normal = ray.Heading;
        var ellipse = new Vector3(along * normal.X * normal.X + across * normal.Y * normal.Y, (along - across) * normal.X * normal.Y, along * normal.Y * normal.Y + across * normal.X * normal.X);
        var center = ray.Center / CellMeters + Vector2.One * (GridSize * 0.5f - 0.5f);
        var halfHeight = Mathf.Sqrt(ellipse.X / (along * across));
        var start = Mathf.Max(0, Mathf.CeilToInt(center.Y - halfHeight));
        var end = Mathf.Min(GridSize - 1, Mathf.FloorToInt(center.Y + halfHeight));
        for (int row = start; row < end + 1; row++)
        {
            AccumulateRow(ray, row, center, ellipse);
        }
    }

    private void AccumulateRow(WaveParticlesRay ray, int row, Vector2 center, Vector3 ellipse)
    {
        var dy = row - center.Y;
        var axis = -ellipse.Y * dy / ellipse.X;
        var crossSection = Mathf.Max(0.0f, 1.0f - (ellipse.Z - ellipse.Y * ellipse.Y / ellipse.X) * dy * dy);
        var halfChord = Mathf.Sqrt(crossSection / ellipse.X);
        var start = Mathf.Max(0, Mathf.CeilToInt(center.X + axis - halfChord));
        var end = Mathf.Min(GridSize - 1, Mathf.FloorToInt(center.X + axis + halfChord));
        var scale = CellMeters * ProfileHalfIntervals / ray.AlongRadius;
        var projected = (start - center.X) * ray.Heading.X + dy * ray.Heading.Y;
        var profileX = ProfileHalfIntervals + ProfilePadding + projected * scale;
        var profileStep = scale * ray.Heading.X;
        var offset = start - center.X - axis;
        var @base = row * GridSize;
        for (int column = start; column < end + 1; column++)
        {
            var radiusWeight = crossSection - ellipse.X * offset * offset;
            var index = @base + column;
            var left = (int)profileX;
            var height = Mathf.Lerp(_profile[left], _profile[left + 1], profileX - left);
            _staging[index] += _wetMask[index] * radiusWeight * radiusWeight * height;
            profileX += profileStep;
            offset += 1.0f;
        }
    }

    public void Upload()
    {
        int layerBytes = _previous.Length * sizeof(float);
        _uploadPixels ??= new byte[2 * layerBytes];
        Buffer.BlockCopy(_previous, 0, _uploadPixels, 0, layerBytes);
        Buffer.BlockCopy(_next, 0, _uploadPixels, layerBytes, layerBytes);
        _uploadImage ??= new Image();
        _uploadImage.SetData(GridSize, GridSize * 2, false, Image.Format.Rf, _uploadPixels);
        if (Texture == null)
            Texture = ImageTexture.CreateFromImage(_uploadImage);
        else
            Texture.Update(_uploadImage);
    }

    public float HeightAt(Vector2 point, float fraction)
    {
        var grid = point / CellMeters + Vector2.One * (GridSize * 0.5f - 0.5f);
        var corner = (Vector2I)grid.Floor();
        if (corner.X < 0 || corner.Y < 0 || corner.X >= GridSize - 1 || corner.Y >= GridSize - 1)
            return 0.0f;
        var index = corner.Y * GridSize + corner.X;
        var weights = grid - (Vector2)corner;
        var previous = Bilinear(_previous, index, weights);
        return Mathf.Lerp(previous, Bilinear(_next, index, weights), fraction);
    }

    private float Bilinear(float[] field, int index, Vector2 weights)
    {
        var near = Mathf.Lerp(field[index], field[index + 1], weights.X);
        var far = Mathf.Lerp(field[index + GridSize], field[index + GridSize + 1], weights.X);
        return Mathf.Lerp(near, far, weights.Y);
    }
}
