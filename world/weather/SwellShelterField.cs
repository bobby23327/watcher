using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using static SwellBarrierMask;

internal sealed class SwellShelterField
{
    private const int SnapshotChannels = 2;
    private const int MaxBacklogSteps = 2;
    private const float InverseExtent = 1 / (2 * HalfExtentMeters);
    private readonly LandSurvey _land;
    private SwellShadowTransport _transport;
    private readonly Image _image;
    private byte[] _visible = new byte[GridSide * GridSide * SnapshotChannels];
    private byte[] _standby = new byte[GridSide * GridSide * SnapshotChannels];
    private Forcing _requested, _scheduled;
    private Task<bool> _prediction;
    private bool _converged, _closed;
    private float _elapsed, _visibleSeconds, _predictedSeconds;
    private sealed record Forcing((Vector2 A, Vector2 B)[] Waterline, Vector2 Heading, float Rise);

    public Vector4 Domain { get; } = new(-HalfExtentMeters, -HalfExtentMeters, InverseExtent, InverseExtent);
    public ImageTexture Texture { get; }
    public float Blend { get; private set; } = 1;
    internal bool IsSettled => _converged && ReferenceEquals(_requested, _scheduled) && _prediction == null && Blend == 1;
    internal long PublishedSteps { get; private set; }

    public SwellShelterField(CoastalBathymetry bed, Vector2 heading,
        IReadOnlyList<(Vector2 A, Vector2 B)> waterline = null, float rise = 0)
        : this(new LandSurvey(bed), Capture(waterline ?? Array.Empty<(Vector2, Vector2)>(), heading, rise), settle: true) { }

    private SwellShelterField(LandSurvey land, Forcing forcing, bool settle)
    {
        _land = land;
        _requested = forcing;
        Array.Fill(_visible, byte.MaxValue);
        Array.Fill(_standby, byte.MaxValue);
        if (settle) SettleAtRequestedWaterline();
        _image = Image.CreateFromData(GridSide, GridSide, false, Image.Format.Rg8, _visible);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    internal SwellShelterField CreateCrossing(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise) =>
        new(_land, Capture(segments, heading, rise), settle: false);

    public void Rebuild(IReadOnlyList<(Vector2 A, Vector2 B)> segments) =>
        Initialize(segments, _requested.Heading, _requested.Rise);

    public void Initialize(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise)
    {
        SetForcing(segments, heading, rise);
        JoinPrediction();
        SettleAtRequestedWaterline();
        UploadVisible();
    }

    private void SettleAtRequestedWaterline()
    {
        _transport ??= new SwellShadowTransport(_land);
        _scheduled = _requested;
        _transport.SetWaterline(_scheduled.Waterline, _scheduled.Heading, _scheduled.Rise);
        _transport.Settle();
        _transport.PackSnapshots(_visible, _visible);
        for (int i = 0; i < _visible.Length; i += SnapshotChannels) _visible[i] = _visible[i + 1];
        _visibleSeconds = _elapsed = 0;
        _converged = true;
        Blend = 1;
    }

    public void SetForcing(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        _requested = Capture(segments, heading, rise);
    }

    private static Forcing Capture(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (!heading.IsFinite() || !heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (!float.IsFinite(rise) || rise < 0 || rise > Ocean.MaxOffshoreRiseM) throw new ArgumentOutOfRangeException(nameof(rise));
        var copy = new (Vector2 A, Vector2 B)[segments.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            var (a, b) = segments[i];
            if (!a.IsFinite() || !b.IsFinite()) throw new ArgumentOutOfRangeException(nameof(segments));
            copy[i] = (a, b);
        }
        return new Forcing(copy, heading, rise);
    }

    public void Advance(float waveDeltaSeconds, float peakLengthMeters)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (!float.IsFinite(waveDeltaSeconds) || waveDeltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(waveDeltaSeconds));
        if (!float.IsFinite(peakLengthMeters) || peakLengthMeters <= 0) throw new ArgumentOutOfRangeException(nameof(peakLengthMeters));
        if (waveDeltaSeconds == 0 || IsSettled) return;
        float interval = CrossingSeconds(_requested.Heading, peakLengthMeters);
        _elapsed = Mathf.Min(_elapsed + waveDeltaSeconds, _visibleSeconds + MaxBacklogSteps * interval);
        if (_elapsed >= _visibleSeconds && _prediction?.IsCompleted == true) PublishPrediction();
        Blend = _visibleSeconds > 0 ? Mathf.Min(1f, _elapsed / _visibleSeconds) : 1f;
        if (IsSettled) _visibleSeconds = _elapsed = 0;
        else if (_prediction == null && (!_converged || !ReferenceEquals(_scheduled, _requested))) Predict(interval);
    }

    private static float CrossingSeconds(Vector2 heading, float peakLengthMeters)
    {
        float groupSpeed = 0.5f * Mathf.Sqrt(FftSeaSpectrum.Gravity * peakLengthMeters / Mathf.Tau);
        return CellMeters / (groupSpeed * Mathf.Max(Mathf.Abs(heading.X), Mathf.Abs(heading.Y)));
    }

    private void Predict(float interval)
    {
        var forcing = _requested;
        bool replaceMask = !ReferenceEquals(_scheduled, forcing);
        _scheduled = forcing;
        _predictedSeconds = interval;
        // One worker owns the floating-point history. The scene thread only reads the published RG pair.
        _prediction = Task.Run(() =>
        {
            bool first = _transport == null;
            _transport ??= new SwellShadowTransport(_land);
            if (replaceMask) _transport.SetWaterline(forcing.Waterline, forcing.Heading, forcing.Rise);
            if (first) _transport.Settle();
            bool converged = first || _transport.AdvanceCell();
            _transport.PackSnapshots(_visible, _standby);
            return converged;
        });
    }

    private void PublishPrediction()
    {
        _converged = _prediction.GetAwaiter().GetResult();
        _prediction = null;
        _elapsed -= _visibleSeconds;
        _visibleSeconds = _predictedSeconds;
        (_visible, _standby) = (_standby, _visible);
        UploadVisible();
        PublishedSteps++;
    }

    private void UploadVisible()
    {
        _image.SetData(GridSide, GridSide, false, Image.Format.Rg8, _visible);
        Texture.Update(_image);
    }

    public float TransmissionAt(Vector2 point)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
        var grid = point / CellMeters + Vector2.One * ((GridSide - 1) * 0.5f);
        if (grid.X < 0 || grid.Y < 0 || grid.X >= GridSide - 1 || grid.Y >= GridSide - 1) return 1;
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        int i = cell.Y * GridSide + cell.X;
        int earlier = SnapshotChannels * i;
        float later = SampleChannel(earlier + 1, uv);
        if (Blend >= 1) return later;
        return Mathf.Lerp(SampleChannel(earlier, uv), later, Blend);
    }

    private float SampleChannel(int pixel, Vector2 uv)
    {
        int farPixel = pixel + GridSide * SnapshotChannels;
        float near = Mathf.Lerp(_visible[pixel], _visible[pixel + SnapshotChannels], uv.X);
        float far = Mathf.Lerp(_visible[farPixel], _visible[farPixel + SnapshotChannels], uv.X);
        return Mathf.Lerp(near, far, uv.Y) / byte.MaxValue;
    }

    internal void FinishPrediction()
    {
        if (_prediction != null) PublishPrediction();
    }

    public void Shutdown()
    {
        if (_closed) return;
        _closed = true;
        JoinPrediction();
        Texture.Dispose();
        _image.Dispose();
    }

    private void JoinPrediction()
    {
        _prediction?.GetAwaiter().GetResult();
        _prediction = null;
    }
}
