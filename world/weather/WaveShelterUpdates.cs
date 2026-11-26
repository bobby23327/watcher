using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal sealed class WaveShelterUpdates
{
    private const float SurveyIntervalSeconds = 0.5f;
    // Half a degree moves the shadow by less than half a metre over its 42 m recovery length.
    private const float BearingResolutionRad = Mathf.Pi / 360f;
    private readonly SwellShelterField _field;
    private readonly WaveParticles _particles;
    internal SwellShelterField CrossingField { get; private set; }
    private Vector2 _crossingHeading;
    private WaveBarrierGeometry _geometry;
    private Vector2 _heading;
    private float _untilSurvey = SurveyIntervalSeconds;
    private Boundary _boundary;
    private Task<Boundary> _slice;
    private bool _hasImpactCoast;
    internal event Action<CoastalImpactCell[]> CoastChanged;
    internal IReadOnlyList<CoastalImpactCell> Coast => _boundary.Cells;

    internal RogueBarrier RogueBarrierAt(Vector2 focus, Vector2 heading, float rise, float tide) =>
        _geometry?.RogueBarrierAt(focus, heading, rise, tide) ?? default;

    private sealed record Boundary(float Rise, IReadOnlyList<(Vector2 A, Vector2 B)> Edges,
        WaveBarrierSegments Reflectors, CoastalImpactCell[] Cells)
    {
        public static Boundary Slice(float rise, CoastalBathymetry bed, IReadOnlyList<(Vector2 A, Vector2 B)> edges)
        {
            return new Boundary(rise, edges, new WaveBarrierSegments(edges), CoastalImpactCells.Build(bed, rise, edges));
        }
    }

    public WaveShelterUpdates(SwellShelterField field, WaveParticles particles, Vector2 heading, float initialRise)
    {
        _field = field;
        _particles = particles;
        _heading = heading;
        _boundary = new Boundary(initialRise, [], WaveBarrierSegments.Empty, []);
    }

    public void Bind(WaveBarrierGeometry geometry, float rise)
    {
        if (_geometry != null) throw new InvalidOperationException("The island's wave barriers are already bound.");
        _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
        _boundary = Boundary.Slice(rise, _particles.Bed, geometry.CaptureWaterlineSampler()(rise));
        _field.Initialize(_boundary.Edges, _heading, rise);
        CrossingField?.Initialize(_boundary.Edges, _crossingHeading, rise);
        PublishCoast();
    }

    public void Advance(float frameSeconds, float waveSeconds, float rise, Vector2 bearing, float peakMeters)
    {
        if (!float.IsFinite(frameSeconds) || frameSeconds < 0) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
        if (!float.IsFinite(waveSeconds) || waveSeconds < 0) throw new ArgumentOutOfRangeException(nameof(waveSeconds));
        if (waveSeconds == 0) return;
        PublishReadyBoundary();
        _untilSurvey -= frameSeconds;
        if (_untilSurvey <= 0)
        {
            _untilSurvey = SurveyIntervalSeconds;
            Survey(rise, bearing);
        }
        _field.Advance(waveSeconds, peakMeters);
        CrossingField?.Advance(waveSeconds, CrossSea.CrossingLength);
    }

    internal void SetCrossing(CrossSea sea)
    {
        if (sea.Blend == 0)
        {
            CloseCrossing();
            return;
        }
        if (CrossingField != null) return;
        _crossingHeading = sea.CrossingHeading;
        CrossingField = new SwellShelterField(_particles.Bed, _crossingHeading, _boundary.Edges, _boundary.Rise);
    }

    internal void CloseCrossing()
    {
        CrossingField?.Shutdown();
        CrossingField = null;
    }

    private void Survey(float rise, Vector2 bearing)
    {
        bool turned = Mathf.Abs(_heading.AngleTo(bearing)) >= BearingResolutionRad;
        if (turned) _heading = bearing;
        if (turned) RequestPropagation();
        if (_slice != null) return;
        bool geometryChanged = _geometry?.Refresh() == true;
        if (_hasImpactCoast && !geometryChanged && rise == _boundary.Rise) return;
        var sample = _geometry?.CaptureWaterlineSampler();
        var bed = _particles.Bed;
        _slice = Task.Run(() => Boundary.Slice(rise, bed, sample?.Invoke(rise) ?? Array.Empty<(Vector2, Vector2)>()));
    }

    private void PublishReadyBoundary()
    {
        if (_slice == null || !_slice.IsCompleted) return;
        _boundary = _slice.GetAwaiter().GetResult();
        _slice = null;
        PublishCoast();
        RequestPropagation();
        CrossingField?.SetForcing(_boundary.Edges, _crossingHeading, _boundary.Rise);
    }

    private void PublishCoast()
    {
        _particles.SetBarrierWaterline(_boundary.Reflectors);
        _hasImpactCoast = true;
        CoastChanged?.Invoke(_boundary.Cells);
    }

    private void RequestPropagation() => _field.SetForcing(_boundary.Edges, _heading, _boundary.Rise);

    public void Detach()
    {
        try
        {
            _slice?.GetAwaiter().GetResult();
        }
        finally
        {
            _geometry?.Shutdown();
            _geometry = null;
            _slice = null;
            _hasImpactCoast = false;
            _field.FinishPrediction();
            CrossingField?.FinishPrediction();
        }
    }
}
