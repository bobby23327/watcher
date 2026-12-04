using Godot;

public partial class Weather
{
    private const float WeatherKilometresPerMetre = 0.001f;
    private Vector2 _voyageOrigin;

    private Vector3 ToWeatherChartPoint(Vector3 worldPosition) =>
        worldPosition + new Vector3(_voyageOrigin.X, 0f, _voyageOrigin.Y);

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
        PublishCloudWallOrigin();
        RebaseWeatherCells(shift * WeatherKilometresPerMetre);
        _rainWhiteout.Rebase(shift);
        _influences.SetVoyageOrigin(originOffset);
        PublishRainField();
        _patchCenterMeters += shift;
        var offset = new Vector3(shift.X, 0, shift.Y);
        _lightning.Rebase(offset);
        _wallDischarges.Rebase(offset);
        foreach (var storm in _stormEvents) storm.Discharges.Rebase(offset);
        _air.RebaseDischarge(Discharges.Strike, Discharges.Pulse);
        PublishConcurrentFlashes(Discharges);
        UpdateCoverage(0);
        InvalidateCloudMaps();
    }

    private void RebaseWeatherCells(Vector2 shift)
    {
        _cloudWind.Rebase(shift);
        foreach (var storm in _stormEvents) storm.Cloud.Rebase(shift);
        if (_clearingCell.Z > 0)
        {
            _clearingCell.X += shift.X;
            _clearingCell.Y += shift.Y;
            _cloudWind.ApplyDrift(_air.Clouds);
        }
        _publishedCloudWind = (_cloudWind.LowDriftKm, ActiveCell.CellAxis);
        PublishCloudWind();
    }
}
