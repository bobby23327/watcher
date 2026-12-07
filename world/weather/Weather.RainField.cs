using Godot;
using System;
using Watcher.Domain.Weather;

public partial class Weather
{
    private const int ProcessRainSource = 0;
    private const float NearbyCurtainRadiusMetres = 112f;
    private const float WhiteoutRainMillimetresPerHour = 40f, WhiteoutWindMetresPerSecond = 20f, WhiteoutGust = 0.8f;
    private readonly RainWhiteout _rainWhiteout = new();
    private WeatherRainField _rainField, _rainFieldBuilder;
    private ulong _rainInfluenceRevision;
    internal RainUpgradeFeatures ActiveRainUpgrade { get; private set; } = RainUpgradeSelection.Requested;
    private bool UsesRainField => (ActiveRainUpgrade & RainUpgradeFeatures.SharedField) != 0;
    private bool UsesRainSolar => (ActiveRainUpgrade & RainUpgradeFeatures.SolarStreaks) != 0;
    internal bool UsesPorchWetness => (ActiveRainUpgrade & RainUpgradeFeatures.PorchWetness) != 0;

    internal void SetRainUpgrade(RainUpgradeFeatures features)
    {
        if ((features & ~RainUpgradeFeatures.All) != 0) throw new ArgumentOutOfRangeException(nameof(features));
        if (ActiveRainUpgrade == features) return;
        bool previouslyWet = UsesPorchWetness;
        ActiveRainUpgrade = features;
        if (!IsNodeReady()) return;
        if (!UsesRainField)
        {
            Rain.ClearRainField();
            _rainField = null;
            _legacyRainSeaLevel = null;
            _rainWhiteout.Clear();
        }
        InvalidateCloudMaps();
        float rainRate = RefreshAir();
        UpdateLight(Clock.Daylight, 0f, rainRate);
        if (previouslyWet != UsesPorchWetness) ApplyPorchWetness();
    }

    internal void ApplyPorchWetness()
    {
        if (GetParent() is WatchStation station && station.GetNodeOrNull<SurfaceRain>("SurfaceRain") is { } surface)
            surface.SetPorchWetnessEnabled(UsesPorchWetness);
    }

    private void PublishRainField(float elapsed = 0f)
    {
        if (!UsesRainField) return;
        var next = _rainFieldBuilder ??= new();
        var eye = RainObserverPosition;
        next.Begin(BackgroundAir.RainRate, CaptureRainFront(), MeanWaterLevelAt(eye));
        if (CellRain) CaptureRainCells(next);
        _influences.CaptureRain(next);
        bool layoutChanged = _influences.RainLayoutRevision != _rainInfluenceRevision;
        _rainInfluenceRevision = _influences.RainLayoutRevision;
        next.Whiteout = _rainWhiteout.Advance(elapsed, eye, elapsed > 0f && CanWhiteout(next, eye));
        if (_rainField == null || !next.Matches(_rainField))
        {
            bool dryChanged = _rainField != null && next.HasRain != _rainField.HasRain;
            (_rainField, _rainFieldBuilder) = (next, _rainField);
            if (dryChanged || layoutChanged) InvalidateCloudMaps();
        }
        Rain.PublishRainField(_air.Clouds, _rainField);
    }

    private float MeanWaterLevelAt(Vector3 world) => _sea.MeanVoyageSurfaceLevelAt(new(world.X, world.Z));

    private bool CanWhiteout(WeatherRainField field, Vector3 eye)
    {
        if (field.RateAt(eye) < WhiteoutRainMillimetresPerHour) return false;
        if (field.Front.Strength > 0f)
        {
            float depth = -CloudWallDistanceAt(eye);
            if (depth >= RainFieldMath.WallRainStart() && depth <= RainFieldMath.WallFullStrengthDepth()) return true;
        }
        var wind = WindAt(eye);
        return wind.Speed >= WhiteoutWindMetresPerSecond
            && wind.GustAt(ToWeatherChartPoint(eye), _weatherClock) >= WhiteoutGust;
    }

    private RainFrontSnapshot CaptureRainFront() => _wall != null && !_atmosphere.OverridesRain
        ? _wall.CaptureRain(_voyageOrigin.X, _voyageOrigin.Y) : default;

    private void CaptureRainCells(WeatherRainField field)
    {
        Vector2 tilt = RegionalAir.Velocity / RainFallSpeed;
        if (_cloudWind.HasCell) field.Add(_cloudWind.CaptureRain(ProcessRainSource, tilt));
        foreach (var storm in _stormEvents) field.Add(storm.Cloud.CaptureRain(storm.RainId, tilt));
    }

    private WeatherRainField CurrentRainField
    {
        get
        {
            if (_rainField != null && _influences.RainLayoutRevision != _rainInfluenceRevision) PublishRainField();
            return _rainField;
        }
    }

    private AirConditions SampleAirWithRainField(Vector3 position, WeatherRainField field)
    {
        var wind = WindAt(position);
        return new(wind.FromDegrees, wind.Speed, field.RateAt(position));
    }

    internal RainFieldSample SampleRainField(Vector3 position) => (CurrentRainField
        ?? throw new InvalidOperationException("The shared rain field is not active.")).Sample(position);

    private void UpdateFieldRainEmission(Vector3 position, float localRate)
    {
        Rain.SetFieldRainRate(localRate, _rainField.CanReach(position, NearbyCurtainRadiusMetres));
    }
}
