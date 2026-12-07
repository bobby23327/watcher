using Godot;

public partial class Weather
{
    private const float WeatherKilometresPerMetre = 0.001f;
    private static readonly StringName CloudChartOrigin = "cloud_chart_origin_km";
    private Vector2 _voyageOrigin;

    private Vector3 ToWeatherChartPoint(Vector3 worldPosition) =>
        worldPosition + new Vector3(_voyageOrigin.X, 0f, _voyageOrigin.Y);

    internal NavigationLightAtmosphere SampleNavigationLightAtmosphere(Vector3 observer) =>
        SampleNavigationLightAtmosphere(observer, out _);

    internal NavigationLightAtmosphere SampleNavigationLightAtmosphere(Vector3 observer, out float rainRate)
    {
        rainRate = RainRateAt(observer);
        return _air.SampleNavigationLightAtmosphere(rainRate, _weatherBlend.Y);
    }

    internal void PrepareVoyageView(Camera3D observer)
    {
        _sea.UpdateSurfaceObserver(observer);
        RefreshDaylightCaches();
        var daylight = Clock.Daylight;
        UpdateLight(daylight, 0f, RainRateAt(observer.GlobalPosition));
        PresentObserver(observer, daylight, 0f, 0f);
    }

    internal void SetVoyageOrigin(Vector2 originOffset)
    {
        _sea.SetVoyageOrigin(originOffset);
        var shift = _voyageOrigin - originOffset;
        if (shift == Vector2.Zero) return;
        _voyageOrigin = originOffset;
        _cloudShadows?.Rebase(shift);
        _coverage.SetVoyageOrigin(_air.Clouds, originOffset);
        CloudShaderSource.Set(_air.Clouds, CloudChartOrigin, originOffset * WeatherKilometresPerMetre);
        PublishCloudWallOrigin();
        RebaseWeatherCells(shift * WeatherKilometresPerMetre);
        Rain.SetChartOrigin(originOffset);
        _rainWhiteout.Rebase(shift);
        _influences.SetVoyageOrigin(originOffset);
        PublishRainField();
        _patchCenterMeters += shift;
        var offset = new Vector3(shift.X, 0, shift.Y);
        _lightning.Rebase(offset);
        _wallDischarges.Rebase(offset);
        foreach (var storm in _stormEvents) storm.Discharges.Rebase(offset);
        var visible = _visibleDischarge ?? _lightning;
        _air.RebaseDischarge(visible.Strike);
        PublishConcurrentFlashes(visible);
        UpdateCoverage(0);
        InvalidateCloudMaps();
    }

    private void RebaseWeatherCells(Vector2 shift)
    {
        _cloudWind.Rebase(shift);
        foreach (var storm in _stormEvents) storm.Cloud.Rebase(shift);
        PublishCloudWind();
    }
}
