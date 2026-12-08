using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

internal sealed class WaveShelterUpdates
{
    private const float SurveyIntervalSeconds = 0.5f;
    private const float WaterlineResolutionM = 0.05f;
    // Half a degree moves the shadow by less than half a metre over its 42 m recovery length.
    private const float BearingResolutionRad = Mathf.Pi / 360f;
    private readonly SwellShelterField _field;
    private readonly WaveParticles _particles;
    private SwellShelterField _crossing;
    private bool _crossingActive;
    internal SwellShelterField CrossingField => _crossingActive ? _crossing : null;
    private Vector2 _crossingHeading;
    private WaveBarrierGeometry _geometry;
    private WaveBarrierWaterlineSampler _geometrySampler;
    private Vector2 _heading;
    private float _untilSurvey = SurveyIntervalSeconds;
    private Boundary _boundary;
    private Task<Boundary> _slice;
    private bool _hasImpactCoast;
    internal event Action<CoastalImpactCell[]> CoastChanged;

    private sealed record Boundary(float Rise, float Tide, IReadOnlyList<(Vector2 A, Vector2 B)> Edges,
        IReadOnlyList<(Vector2 A, Vector2 B)> ImpactEdges, WaveBarrierSegments Reflectors, CoastalImpactCell[] Cells)
    {
        public bool WaterlineMoved(float rise, float tide)
        {
            // Local rise weights range from zero near protected shores to one offshore.
            float tideShift = tide - Tide;
            float riseShift = rise - Rise;
            return Mathf.Max(Mathf.Abs(tideShift), Mathf.Abs(tideShift + riseShift)) >= WaterlineResolutionM;
        }

        public static Boundary Slice(float rise, float tide, CoastalBathymetry bed, WaveBarrierWaterlines lines, Boundary previous = null)
        {
            bool sameWaves = previous != null && lines.Waves.SequenceEqual(previous.Edges);
            bool sameImpacts = previous != null && previous.Rise == rise && lines.Impacts.SequenceEqual(previous.ImpactEdges);
            return new(rise, tide, sameWaves ? previous.Edges : lines.Waves, lines.Impacts,
                sameWaves ? previous.Reflectors : new WaveBarrierSegments(lines.Waves),
                sameImpacts ? previous.Cells : CoastalImpactCells.Build(bed, rise, lines.Impacts));
        }
    }

    public WaveShelterUpdates(SwellShelterField field, WaveParticles particles, Vector2 heading, float initialRise, float initialTide)
    {
        _field = field;
        _particles = particles;
        _heading = heading;
        _boundary = new Boundary(initialRise, initialTide, [], [], WaveBarrierSegments.Empty, []);
    }

    public void Bind(WaveBarrierGeometry geometry, float rise, float tide)
    {
        if (_geometry != null) throw new InvalidOperationException("The island's wave barriers are already bound.");
        _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
        _geometrySampler = geometry.CaptureWaterlineSampler();
        _boundary = Boundary.Slice(rise, tide, _particles.Bed, _geometrySampler(rise, tide));
        _field.Initialize(_boundary.Edges, _heading, rise);
        RequestCrossingPropagation();
        _particles.SetBarrierWaterline(_boundary.Reflectors);
        PublishCoast();
    }

    public void Advance(float frameSeconds, float waveSeconds, float rise, float tide, Vector2 bearing, float peakMeters)
    {
        if (!float.IsFinite(frameSeconds) || frameSeconds < 0) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
        if (!float.IsFinite(waveSeconds) || waveSeconds < 0) throw new ArgumentOutOfRangeException(nameof(waveSeconds));
        if (waveSeconds == 0) return;
        PublishReadyBoundary();
        _untilSurvey -= frameSeconds;
        if (_untilSurvey <= 0)
        {
            _untilSurvey = SurveyIntervalSeconds;
            Survey(rise, tide, bearing);
        }
        _field.Advance(waveSeconds, peakMeters);
        CrossingField?.Advance(waveSeconds, CrossSea.CrossingLength);
    }

    internal void SetCrossing(CrossSea sea)
    {
        if (sea.Blend == 0)
        {
            // Keep the single field available for reactivation without waiting for its last prediction.
            _crossingActive = false;
            return;
        }
        if (_crossingActive) return;
        _crossingActive = true;
        _crossingHeading = sea.CrossingHeading;
        if (_crossing == null) _crossing = _field.CreateCrossing(_boundary.Edges, _crossingHeading, _boundary.Rise);
        else RequestCrossingPropagation();
    }

    internal void CloseCrossing()
    {
        _crossing?.Shutdown();
        _crossing = null;
        _crossingActive = false;
    }

    private void Survey(float rise, float tide, Vector2 bearing)
    {
        bool turned = Mathf.Abs(_heading.AngleTo(bearing)) >= BearingResolutionRad;
        if (turned) _heading = bearing;
        if (turned) RequestPropagation();
        if (_slice != null) return;
        bool geometryChanged = _geometry?.Refresh() == true;
        if (geometryChanged) _geometrySampler = _geometry.CaptureWaterlineSampler();
        if (_hasImpactCoast && !geometryChanged && !_boundary.WaterlineMoved(rise, tide)) return;
        var sample = _geometrySampler;
        var bed = _particles.Bed;
        var previous = _hasImpactCoast ? _boundary : null;
        _slice = Task.Run(() => Boundary.Slice(rise, tide, bed, sample?.Invoke(rise, tide) ?? new([], []), previous));
    }

    private void PublishReadyBoundary()
    {
        if (_slice == null || !_slice.IsCompleted) return;
        var previous = _boundary;
        _boundary = _slice.GetAwaiter().GetResult();
        _slice = null;
        if (previous.Reflectors != _boundary.Reflectors) _particles.SetBarrierWaterline(_boundary.Reflectors);
        PublishCoast();
        if (previous.Edges != _boundary.Edges || previous.Rise != _boundary.Rise)
        {
            RequestPropagation();
            RequestCrossingPropagation();
        }
    }

    private void PublishCoast()
    {
        _hasImpactCoast = true;
        CoastChanged?.Invoke(_boundary.Cells);
    }

    private void RequestPropagation() => _field.SetForcing(_boundary.Edges, _heading, _boundary.Rise);

    private void RequestCrossingPropagation() =>
        CrossingField?.SetForcing(_boundary.Edges, _crossingHeading, _boundary.Rise);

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
            _geometrySampler = null;
            _slice = null;
            _hasImpactCoast = false;
            _field.FinishPrediction();
            _crossing?.FinishPrediction();
        }
    }
}
