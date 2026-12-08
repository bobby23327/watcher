using Godot;
using System;
using System.Collections.Generic;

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
    private const int ProfileSamples = ProfileIntervals + 1 + 2 * ProfilePadding;
    private const int RasterLanes = 3, RowsPerLane = 256;
    public ImageTexture Texture;
    private float[] _previous;
    private float[] _next;
    private float[] _staging;
    private readonly float[] _wetMask;
    private readonly Vector2I[] _wetColumns = new Vector2I[GridSize];
    private readonly SeaWorkerLanes _raster;
    private readonly List<Stamp> _stamps = new(WaveParticlesSolver.StormCount);
    private Vector3[] _angles = new Vector3[WaveParticlesSolver.StormCount * ProfileSamples];
    private int _rowWork, _laneCount, _firstWetRow = GridSize, _wetRowEnd;
    private readonly record struct RasterRow(int Row, int Start, int End, float Weight, float Offset, float Profile);
    private readonly record struct Stamp(Vector2 Center, Vector2 Heading, Vector3 Ellipse, float Scale,
        int FirstRow, int EndRow, Vector3 Weights, float Amplitude)
    {
        internal float Step => Scale * Heading.X;
    }
    private byte[] _uploadPixels;
    private Image _uploadImage;
    private readonly ShoreBreakerTrain _shoreBreakers = new();
    private readonly ShoreCrestEnds _crestEnds = new();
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
        _raster = new(RasterLanes, RasterizeLane);
    }

    public void SurveyWetCells(CoastalBathymetry bed, float offshoreRiseMeters = 0)
    {
        _firstWetRow = GridSize;
        _wetRowEnd = 0;
        for (int row = 0; row < GridSize; row++)
        {
            int first = GridSize, last = -1;
            for (int column = 0; column < GridSize; column++)
            {
                var p = CellCenter(column, row);
                var edge = HalfDomainM - Mathf.Max(Mathf.Abs(p.X), Mathf.Abs(p.Y));
                var wet = Mathf.SmoothStep(0.0f, FullPacketDepthM, bed.DepthAt(p, offshoreRiseMeters));
                float mask = wet * Mathf.SmoothStep(CellMeters, EdgeFadeM, edge);
                _wetMask[row * GridSize + column] = mask;
                if (mask == 0f) continue;
                first = Math.Min(first, column);
                last = column;
            }
            _wetColumns[row] = new(first, last + 1);
            if (last < 0) continue;
            _firstWetRow = Math.Min(_firstWetRow, row);
            _wetRowEnd = row + 1;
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
            _earlierBreak.Heading.Lerp(_laterBreak.Heading, fraction), _crestEnds);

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
        ArgumentNullException.ThrowIfNull(rays);
        int count = rays.Count;
        BeginRaster(count);
        for (int index = 0; index < count; index++) AddStamp(rays[index]);
        RasterizeStamps();
    }

    internal void RasterizePackets(WaveParticlesRay[] rays)
    {
        BeginRaster(rays.Length);
        foreach (var ray in rays) AddStamp(ray);
        RasterizeStamps();
    }

    private void BeginRaster(int count)
    {
        _stagingMeasured = false;
        Array.Clear(_staging);
        _stamps.Clear();
        _rowWork = 0;
        if (_angles.Length / ProfileSamples < count)
            _angles = new Vector3[checked(count * ProfileSamples)];
    }

    private void RasterizeStamps()
    {
        _laneCount = Math.Clamp(_rowWork / RowsPerLane, 1, Math.Min(RasterLanes, System.Environment.ProcessorCount));
        _raster.Run(_laneCount);
    }

    private void RasterizeLane(int lane)
    {
        int first = GridSize * lane / _laneCount, end = GridSize * (lane + 1) / _laneCount;
        Span<float> profile = stackalloc float[ProfileSamples];
        for (int i = 0; i < _stamps.Count; i++)
        {
            var stamp = _stamps[i];
            var angles = _angles.AsSpan(i * ProfileSamples, ProfileSamples);
            ulong sampled = 0;
            for (int row = Math.Max(first, stamp.FirstRow), last = Math.Min(end, stamp.EndRow); row < last; row++)
            {
                if (TryPlanRow(row, stamp, out var raster))
                    AccumulateRow(raster, stamp, angles, profile, ref sampled);
            }
        }
    }

    private static Vector3 PrepareProfile(WaveParticlesRay ray, Span<Vector3> angles)
    {
        var waveNumbers = ray.WaveNumbers;
        var footprint = waveNumbers * (0.5f * CellMeters);
        var weights = WaveParticlesRay.SpectralWeights * CellAverage(footprint * ray.Heading.X) * CellAverage(footprint * ray.Heading.Y);
        var phaseStep = waveNumbers * (ray.AlongRadius / ProfileHalfIntervals);
        var angle = -waveNumbers * ray.AlongRadius - ray.Phases - ProfilePadding * phaseStep;
        // Repeated addition preserves the phase of each table entry when a lane first needs its cosine.
        for (int index = 0; index < angles.Length; index++)
        {
            angles[index] = angle;
            angle += phaseStep;
        }
        return weights;
    }

    private static Vector3 CellAverage(Vector3 halfPhase)
    {
        // Integrating across one cell suppresses near-Nyquist shoaling waves before they enter the shared height atlas.
        var x2 = halfPhase * halfPhase;
        return Vector3.One - x2 / 6.0f + x2 * x2 / 120.0f - x2 * x2 * x2 / 5040.0f;
    }

    private void AddStamp(WaveParticlesRay ray)
    {
        if (!(ray.Age < ray.Lifetime && ray.Amplitude > 0.0f)) return;
        var ellipse = Footprint(ray, out float halfHeight);
        var center = ray.Center / CellMeters + Vector2.One * (GridSize * 0.5f - 0.5f);
        int first = Math.Max(_firstWetRow, Mathf.CeilToInt(center.Y - halfHeight));
        int end = Math.Min(_wetRowEnd - 1, Mathf.FloorToInt(center.Y + halfHeight)) + 1;
        if (first >= end) return;
        float scale = CellMeters * ProfileHalfIntervals / ray.AlongRadius;
        var weights = PrepareProfile(ray, _angles.AsSpan(_stamps.Count * ProfileSamples, ProfileSamples));
        _stamps.Add(new(center, ray.Heading, ellipse, scale, first, end, weights, ray.Amplitude));
        _rowWork += end - first;
    }

    private static Vector3 Footprint(WaveParticlesRay ray, out float halfHeight)
    {
        float along = Mathf.Pow(CellMeters / ray.AlongRadius, 2), across = Mathf.Pow(CellMeters / ray.CrestRadius, 2);
        var normal = ray.Heading;
        var ellipse = new Vector3(along * normal.X * normal.X + across * normal.Y * normal.Y,
            (along - across) * normal.X * normal.Y, along * normal.Y * normal.Y + across * normal.X * normal.X);
        halfHeight = Mathf.Sqrt(ellipse.X / (along * across));
        return ellipse;
    }

    private bool TryPlanRow(int row, in Stamp wave, out RasterRow stamp)
    {
        stamp = default;
        var wet = _wetColumns[row];
        if (wet.X >= wet.Y) return false;
        var (center, normal, ellipse, scale, _, _, _, _) = wave;
        var dy = row - center.Y;
        var axis = -ellipse.Y * dy / ellipse.X;
        var crossSection = Mathf.Max(0.0f, 1.0f - (ellipse.Z - ellipse.Y * ellipse.Y / ellipse.X) * dy * dy);
        var halfChord = Mathf.Sqrt(crossSection / ellipse.X);
        int start = Math.Max(0, Mathf.CeilToInt(center.X + axis - halfChord));
        int end = Math.Min(wet.Y - 1, Mathf.FloorToInt(center.X + axis + halfChord));
        if (Math.Max(start, wet.X) > end) return false;
        float projected = (start - center.X) * normal.X + dy * normal.Y;
        float profile = ProfileHalfIntervals + ProfilePadding + projected * scale;
        float offset = start - center.X - axis;
        for (; start < wet.X; start++)
        {
            profile += wave.Step;
            offset += 1.0f;
        }
        stamp = new(row, start, end + 1, crossSection, offset, profile);
        return true;
    }

    private void AccumulateRow(RasterRow row, in Stamp wave, ReadOnlySpan<Vector3> angles, Span<float> profile, ref ulong sampled)
    {
        float offset = row.Offset, profileX = row.Profile;
        float step = wave.Step, curvature = wave.Ellipse.X;
        int baseIndex = row.Row * GridSize;
        for (int index = baseIndex + row.Start, end = baseIndex + row.End; index < end; index++)
        {
            if (_wetMask[index] != 0f)
            {
                float radiusWeight = row.Weight - curvature * offset * offset;
                int left = (int)profileX;
                ulong entries = 3UL << left;
                if ((sampled & entries) != entries) LoadProfilePair(left, wave, angles, profile, ref sampled);
                float height = Mathf.Lerp(profile[left], profile[left + 1], profileX - left);
                _staging[index] += _wetMask[index] * radiusWeight * radiusWeight * height;
            }
            profileX += step;
            offset += 1.0f;
        }
    }

    private static void LoadProfilePair(int left, in Stamp wave, ReadOnlySpan<Vector3> angles, Span<float> profile,
        ref ulong sampled)
    {
        for (int index = left; index <= left + 1; index++)
        {
            ulong entry = 1UL << index;
            if ((sampled & entry) != 0) continue;
            var angle = angles[index];
            var modes = new Vector3(Mathf.Cos(angle.X), Mathf.Cos(angle.Y), Mathf.Cos(angle.Z));
            profile[index] = wave.Amplitude * wave.Weights.Dot(modes);
            sampled |= entry;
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
