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
    private readonly Vector2 _offshoreAxis;
    private WaveBarrierGeometry _geometry;
    private Vector2 _heading;
    private float _untilSurvey = SurveyIntervalSeconds;
    private Boundary _boundary;
    private Task<Boundary> _slice;

    private sealed record Boundary(float Rise, IReadOnlyList<(Vector2 A, Vector2 B)> Edges, WaveBarrierSegments Reflectors)
    {
        public static Boundary Slice(float rise, Func<float, IReadOnlyList<(Vector2 A, Vector2 B)>> sample)
        {
            var edges = sample(rise);
            return new Boundary(rise, edges, new WaveBarrierSegments(edges));
        }
    }

    public WaveShelterUpdates(SwellShelterField field, WaveParticles particles, Vector2 offshoreAxis, float initialRise)
    {
        _field = field;
        _particles = particles;
        _offshoreAxis = offshoreAxis;
        _heading = FftSeaSpectrum.OffshoreSwellHeading(offshoreAxis, 0);
        _boundary = new Boundary(initialRise, Array.Empty<(Vector2, Vector2)>(), WaveBarrierSegments.Empty);
    }

    public void Bind(WaveBarrierGeometry geometry, float rise)
    {
        if (_geometry != null) throw new InvalidOperationException("The island's wave barriers are already bound.");
        _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
        _boundary = Boundary.Slice(rise, geometry.CaptureWaterlineSampler());
        _field.Initialize(_boundary.Edges, _heading, rise);
        _particles.SetBarrierWaterline(_boundary.Reflectors);
    }

    public void Advance(float frameSeconds, float waveSeconds, float rise, float stormWeight, float peakMeters)
    {
        if (!float.IsFinite(frameSeconds) || frameSeconds < 0) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
        if (!float.IsFinite(waveSeconds) || waveSeconds < 0) throw new ArgumentOutOfRangeException(nameof(waveSeconds));
        if (waveSeconds == 0) return;
        PublishReadyBoundary();
        _untilSurvey -= frameSeconds;
        if (_untilSurvey <= 0)
        {
            _untilSurvey = SurveyIntervalSeconds;
            Survey(rise, stormWeight);
        }
        _field.Advance(waveSeconds, peakMeters);
    }

    private void Survey(float rise, float stormWeight)
    {
        var bearing = FftSeaSpectrum.OffshoreSwellHeading(_offshoreAxis, stormWeight);
        bool turned = Mathf.Abs(_heading.AngleTo(bearing)) >= BearingResolutionRad;
        if (turned) _heading = bearing;
        if (_geometry == null && rise != _boundary.Rise)
        {
            _boundary = _boundary with { Rise = rise };
            RequestPropagation();
        }
        else if (turned) RequestPropagation();
        if (_slice != null || _geometry == null) return;
        bool geometryChanged = _geometry.Refresh();
        if (!geometryChanged && rise == _boundary.Rise) return;
        var sample = _geometry.CaptureWaterlineSampler();
        _slice = Task.Run(() => Boundary.Slice(rise, sample));
    }

    private void PublishReadyBoundary()
    {
        if (_slice == null || !_slice.IsCompleted) return;
        _boundary = _slice.GetAwaiter().GetResult();
        _slice = null;
        _particles.SetBarrierWaterline(_boundary.Reflectors);
        RequestPropagation();
    }

    private void RequestPropagation() => _field.SetForcing(_boundary.Edges, _heading, _boundary.Rise);

    public void Shutdown()
    {
        try
        {
            _slice?.GetAwaiter().GetResult();
        }
        finally
        {
            _geometry?.Shutdown();
            _field.Shutdown();
        }
    }
}
