using Godot;
using System;

internal sealed class BoatHullWetness
{
    internal const string PlatingPath = "Deck/Launch/survey_launch";
    private const float UpdateInterval = 1f / 15f;
    private const float DryHeight = -1.3f;
    private const float HighestWetHeight = 1.25f;
    private const float DryingSeconds = 16f;
    private const float FreshWashSeconds = 0.30f;
    private const float RainFullRate = 24f;
    private const float BowRunupMeters = 0.36f;
    private const float MinimumVerticalProjection = 0.35f;
    private const int WaterlineStations = 4;
    private static readonly Vector4 DryLine = new(DryHeight, DryHeight, DryHeight, DryHeight);
    private static readonly Vector4 StationZ = new(-3.5f, -1.6f, 0.45f, 3.25f);
    private static readonly Vector4 StationX = new(0.44f, 1.01f, 1.11f, 0.94f);
    private static readonly StringName PortLine = "launch_wet_port";
    private static readonly StringName StarboardLine = "launch_wet_starboard";
    private static readonly StringName WeatherState = "launch_wet_weather";

    private readonly MeshInstance3D _plating;
    private readonly RenderedWaterDepthSampler _sampleDepths;
    private readonly Func<Vector3, AirConditions> _atmosphere;
    private Vector4 _port = DryLine;
    private Vector4 _starboard = DryLine;
    private float _elapsed = UpdateInterval;
    private float _rain;
    private float _wash;
    private float _deckSplash;
    private float _time;
    private Vector4? _publishedPort, _publishedStarboard, _publishedWeather;

    internal BoatHullWetness(MeshInstance3D plating, Func<Vector2, float> waterHeight, Func<Vector3, AirConditions> atmosphere)
        : this(plating, AsBatchSampler(waterHeight), atmosphere) { }

    internal BoatHullWetness(MeshInstance3D plating, RenderedWaterDepthSampler sampleDepths, Func<Vector3, AirConditions> atmosphere)
    {
        ArgumentNullException.ThrowIfNull(plating);
        ArgumentNullException.ThrowIfNull(sampleDepths);
        ArgumentNullException.ThrowIfNull(atmosphere);
        _plating = plating;
        _sampleDepths = sampleDepths;
        _atmosphere = atmosphere;
    }

    private static RenderedWaterDepthSampler AsBatchSampler(Func<Vector2, float> height)
    {
        ArgumentNullException.ThrowIfNull(height);
        return (points, depths) =>
        {
            for (int i = 0; i < points.Length; i++) depths[i] = height(new(points[i].X, points[i].Z)) - points[i].Y;
        };
    }

    internal void Advance(float seconds, bool nearby, Transform3D hull)
    {
        _elapsed = Mathf.Min(_elapsed + seconds, DryingSeconds);
        if (!nearby || _elapsed < UpdateInterval) return;
        float duration = _elapsed;
        _elapsed = 0f;
        _time += duration;
        var air = _atmosphere(hull.Origin);
        float drying = Mathf.Lerp(0.75f, 1.6f, Mathf.SmoothStep(2f, 16f, air.WindSpeed));
        float recession = (HighestWetHeight - DryHeight) / DryingSeconds * drying * duration;
        float desiredRain = Mathf.SmoothStep(0f, RainFullRate, air.RainRate);
        float rainTime = _rain > desiredRain ? DryingSeconds / drying : FreshWashSeconds;
        _rain = Mathf.MoveToward(_rain, desiredRain, duration / rainTime);
        SampleWetLines(hull, recession);
        _wash = Mathf.MoveToward(_wash, 0f, duration / FreshWashSeconds);
        _deckSplash = Mathf.MoveToward(_deckSplash, 0f, duration * drying / DryingSeconds);
        Publish();
    }

    private void SampleWetLines(Transform3D pose, float recession)
    {
        Span<Vector3> points = stackalloc Vector3[2 * WaterlineStations];
        Span<float> depths = stackalloc float[2 * WaterlineStations];
        for (int i = 0; i < WaterlineStations; i++)
        {
            points[i] = pose * new Vector3(-StationX[i], 0f, StationZ[i]);
            points[WaterlineStations + i] = pose * new Vector3(StationX[i], 0f, StationZ[i]);
        }
        _sampleDepths(points, depths);
        float verticalScale = Mathf.Max(MinimumVerticalProjection, pose.Basis.Y.Y);
        _port = WetLine(depths[..WaterlineStations], _port, recession, verticalScale);
        _starboard = WetLine(depths[WaterlineStations..], _starboard, recession, verticalScale);
    }

    private Vector4 WetLine(ReadOnlySpan<float> depths, Vector4 memory, float recession, float verticalScale)
    {
        for (int i = 0; i < WaterlineStations; i++)
        {
            if (!float.IsFinite(depths[i])) throw new InvalidOperationException("Hull wetness needs a finite water level.");
            float height = depths[i] / verticalScale;
            if (i == 0) height += _wash * BowRunupMeters;
            memory[i] = Mathf.Clamp(Mathf.Max(height, memory[i] - recession), DryHeight, HighestWetHeight);
        }
        return memory;
    }

    internal void WashBow(float strength)
    {
        _wash = Mathf.Max(_wash, strength);
        _deckSplash = Mathf.Max(_deckSplash, strength);
    }

    internal void Reset()
    {
        _port = _starboard = DryLine;
        _rain = _wash = _deckSplash = _time = 0f;
        _elapsed = UpdateInterval;
        Publish();
    }

    private void Publish()
    {
        PublishChanged(PortLine, _port, ref _publishedPort);
        PublishChanged(StarboardLine, _starboard, ref _publishedStarboard);
        PublishChanged(WeatherState, new Vector4(_rain, _time, _deckSplash, 0f), ref _publishedWeather);
    }

    private void PublishChanged(StringName name, Vector4 value, ref Vector4? published)
    {
        if (published == value) return;
        _plating.SetInstanceShaderParameter(name, value);
        published = value;
    }
}
