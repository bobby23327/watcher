using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class ShoreBackwashField : IDisposable
{
    internal const float SpacingM = 2f;
    internal const float SampleSeconds = 0.1f;
    private const float MaxGapSeconds = 1.5f;
    private const float ShoreBandM = 10f;
    private const float FullShoreBandM = 4.5f;
    private const float DeepColumnM = 5.5f;
    private const float FullShallowColumnM = 2.1f;
    private const float FilmDepthM = 0.34f;
    private const float DryMarginM = 0.008f;
    private const int SitesPerWorker = 160, MaxWorkers = 3;
    private readonly record struct Site(Vector2 Point, int Pixel, float Bed, float Influence, float Slope);
    private readonly record struct Observation(int First, int Count, int Lanes, bool Inflow,
        Func<int, bool> Connected, Func<int, Vector2, float> Incoming);

    private readonly Rect2 _domain;
    private readonly Vector2I _size;
    private readonly Site[] _sites;
    private readonly float[] _depth;
    private readonly float[] _incidentColumn;
    private readonly byte[] _pixels;
    private readonly Image _upload;
    private readonly ImageTexture _texture;
    private readonly SeaWorkerLanes _lanes;
    private Observation _observation;
    private float _lastSample = float.NaN, _lastClock = float.NaN;
    private bool _hasWater;
    private int _observed;
    private float _previousHeight, _nextHeight;

    private Vector4 Grid { get; }
    internal float Blend { get; private set; }
    internal float PublishedUpperHeight => Mathf.Max(_previousHeight, _nextHeight);
    internal int SamplingSites => _sites.Length;
    internal Vector2 SamplingPosition(int site) => _sites[site].Point;

    internal ShoreBackwashField(CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        _size = (Vector2I)(bed.Bounds.Size / SpacingM).Ceil() + 2 * Vector2I.One;
        _domain = new(bed.Bounds.Position - SpacingM * Vector2.One, (Vector2)_size * SpacingM);
        var inverse = Vector2.One / _domain.Size;
        Grid = new(inverse.X, inverse.Y, -_domain.Position.X * inverse.X, -_domain.Position.Y * inverse.Y);
        _sites = FindShore(bed);
        _lanes = new(MaxWorkers, ObserveLane);
        _depth = new float[_sites.Length];
        _incidentColumn = new float[_sites.Length];
        _pixels = new byte[checked(_size.X * _size.Y * 4 * sizeof(ushort))];
        _upload = Image.CreateFromData(_size.X, _size.Y, false, Image.Format.Rgbah, _pixels);
        _texture = ImageTexture.CreateFromImage(_upload);
    }

    private Site[] FindShore(CoastalBathymetry bed)
    {
        var sites = new List<Site>();
        for (int y = 1; y < _size.Y - 1; y++)
        for (int x = 1; x < _size.X - 1; x++)
        {
            var point = _domain.Position + (new Vector2(x, y) + 0.5f * Vector2.One) * SpacingM;
            if (!bed.Bounds.HasPoint(point)) continue;
            var shore = bed.ShoreProfile(point, 0);
            float influence = 1f - Mathf.SmoothStep(FullShoreBandM, ShoreBandM, Mathf.Abs(shore.Distance));
            if (influence <= 0) continue;
            var dx = Vector2.Right * bed.CellMeters;
            var dz = Vector2.Down * bed.CellMeters;
            float sx = bed.ShoreProfile(point + dx, 0).Depth - bed.ShoreProfile(point - dx, 0).Depth;
            float sz = bed.ShoreProfile(point + dz, 0).Depth - bed.ShoreProfile(point - dz, 0).Depth;
            float slope = new Vector2(sx, sz).Length() / (2 * bed.CellMeters);
            sites.Add(new(point, y * _size.X + x, -shore.Depth, influence, Mathf.Clamp(slope, 0f, 1f)));
        }
        return sites.ToArray();
    }

    internal void Bind(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        material.SetShaderParameter("shore_backwash", _texture);
        material.SetShaderParameter("shore_backwash_grid", Grid);
        material.SetShaderParameter("shore_backwash_blend", Blend);
    }

    internal void Advance(float waveClock, bool allowInflow, Func<int, bool> connected, Func<int, Vector2, float> incomingHeight)
    {
        if (!float.IsFinite(waveClock)) throw new ArgumentOutOfRangeException(nameof(waveClock));
        ArgumentNullException.ThrowIfNull(connected);
        ArgumentNullException.ThrowIfNull(incomingHeight);
        if (waveClock < _lastClock || waveClock - _lastClock > MaxGapSeconds) Reset();
        if (waveClock == _lastClock) return;
        _lastClock = waveClock;
        if (float.IsNaN(_lastSample)) _lastSample = waveClock;
        float elapsed = waveClock - _lastSample;
        Blend = Mathf.Clamp(elapsed / SampleSeconds, 0f, 1f);
        // Sample adjacent stretches over the display frames of one interval; publish a complete coast together.
        int through = Mathf.CeilToInt(Blend * _sites.Length);
        if (allowInflow || _hasWater) Observe(through, allowInflow, connected, incomingHeight);
        _observed = through;
        if (elapsed < SampleSeconds) return;
        _lastSample = waveClock;
        _observed = 0;
        Blend = 0f;
        if (!allowInflow && !_hasWater) return;
        Publish(elapsed);
        _upload.SetData(_size.X, _size.Y, false, Image.Format.Rgbah, _pixels);
        _texture.Update(_upload);
    }

    private void Observe(int through, bool inflow, Func<int, bool> connected, Func<int, Vector2, float> incoming)
    {
        int first = _observed, count = through - first;
        int workers = Math.Clamp(count / SitesPerWorker, 1, Math.Min(MaxWorkers, System.Environment.ProcessorCount));
        _observation = new(first, count, workers, inflow, connected, incoming);
        // Observation must join before the sea can advance the published endpoints.
        try { _lanes.Run(workers); }
        finally { _observation = default; }
    }

    private void ObserveLane(int lane)
    {
        var (first, count, lanes, inflow, connected, incoming) = _observation;
        ObserveRange(first + count * lane / lanes, first + count * (lane + 1) / lanes, inflow, connected, incoming);
    }

    private void ObserveRange(int from, int through, bool inflow, Func<int, bool> connected, Func<int, Vector2, float> incoming)
    {
        for (int i = from; i < through; i++)
        {
            ref readonly var site = ref _sites[i];
            if (!connected(i)) { _incidentColumn[i] = -1f; continue; }
            float surface = inflow ? incoming(i, site.Point) : site.Bed;
            if (!float.IsFinite(surface)) throw new InvalidOperationException($"Non-finite incident water at {site.Point}.");
            _incidentColumn[i] = Mathf.Max(0f, surface - site.Bed);
        }
    }

    private void Publish(float elapsed)
    {
        var data = MemoryMarshal.Cast<byte, Half>(_pixels);
        _hasWater = false;
        _previousHeight = _nextHeight;
        _nextHeight = 0;
        for (int i = 0; i < _sites.Length; i++)
        {
            ref readonly var site = ref _sites[i];
            int p = 4 * site.Pixel;
            data[p] = data[p + 2];
            data[p + 1] = data[p + 3];
            var wet = Reservoir(i, elapsed, _incidentColumn[i]);
            data[p + 2] = (Half)(wet.X * wet.Y);
            data[p + 3] = (Half)wet.Y;
            if (data[p + 3] > (Half)0) _nextHeight = Mathf.Max(_nextHeight, (float)data[p + 2] / (float)data[p + 3]);
            _hasWater |= _depth[i] > 0f || (float)data[p + 1] > 0f;
        }
    }

    private Vector2 Reservoir(int i, float elapsed, float column)
    {
        ref readonly var site = ref _sites[i];
        if (column < 0f)
        {
            _depth[i] = 0;
            return Vector2.Zero;
        }
        float excess = Mathf.Max(0, _depth[i] - column);
        // Bottom friction leaves a sheet on a gentle shelf. A steep face drains more freely into the open sea.
        float discharge = Mathf.Lerp(0.42f, 0.91f, site.Slope);
        // The final shallow sheet drains through bed friction. A fixed depth loss per tick would
        // uncover a sloping bench abruptly as its last few centimetres lose coverage.
        float leakage = Mathf.Lerp(0.045f, 0.085f, site.Slope);
        float remaining = (excess + leakage / discharge) * Mathf.Exp(-discharge * elapsed) - leakage / discharge;
        float headLimit = Mathf.Lerp(1.60f, 1.05f, site.Slope);
        float depth = column + Mathf.Clamp(remaining, 0f, headLimit);
        _depth[i] = depth;
        float shallow = 1f - Mathf.SmoothStep(FullShallowColumnM, DeepColumnM, depth);
        float wet = Mathf.SmoothStep(DryMarginM, FilmDepthM, depth) * shallow * site.Influence;
        return new(site.Bed + depth, wet);
    }

    internal float ResolveHeight(Vector2 point, float incomingHeight)
    {
        if (!_hasWater || !_domain.HasPoint(point)) return incomingHeight;
        var grid = (point - _domain.Position) / SpacingM - 0.5f * Vector2.One;
        int x = Mathf.Clamp(Mathf.FloorToInt(grid.X), 0, _size.X - 2);
        int y = Mathf.Clamp(Mathf.FloorToInt(grid.Y), 0, _size.Y - 2);
        var f = (grid - new Vector2(x, y)).Clamp(Vector2.Zero, Vector2.One);
        int i = y * _size.X + x;
        var top = Tap(i).Lerp(Tap(i + 1), f.X);
        var bottom = Tap(i + _size.X).Lerp(Tap(i + _size.X + 1), f.X);
        var wet = top.Lerp(bottom, f.Y);
        var retained = new Vector2(wet.X, wet.Y).Lerp(new(wet.Z, wet.W), Blend);
        return incomingHeight + Mathf.Max(0f, retained.X - incomingHeight * retained.Y);
    }

    private Vector4 Tap(int index)
    {
        var rgba = MemoryMarshal.Cast<byte, Half>(_pixels);
        int start = 4 * index;
        return new((float)rgba[start], (float)rgba[start + 1], (float)rgba[start + 2], (float)rgba[start + 3]);
    }

    internal void Reset()
    {
        _lastClock = _lastSample = float.NaN;
        _observed = 0;
        Array.Clear(_incidentColumn);
        Blend = 0;
        if (!_hasWater) return;
        _hasWater = false;
        _previousHeight = _nextHeight = 0;
        Array.Clear(_depth);
        Array.Clear(_pixels);
        _upload.SetData(_size.X, _size.Y, false, Image.Format.Rgbah, _pixels);
        _texture.Update(_upload);
    }

    public void Dispose()
    {
        _texture.Dispose();
        _upload.Dispose();
    }
}
