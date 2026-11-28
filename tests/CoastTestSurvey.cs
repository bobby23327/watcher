using Godot;
using System;

internal static class CoastTestSurvey
{
    // Use the surveyed cell center so station rotation cannot round a point onto the adjacent texel.
    internal static readonly Vector2 WatchGrottoPool = new(42.21875f, -114.09375f);
    internal static readonly StationTidalSounding WatchGrottoSounding = new(-0.8589f, -0.7056f, 0.1533f);

    public static CoastSurveyDefinition Definition => GD.Load<CoastSurveyDefinition>("res://world/weather/island_survey.tres")
        ?? throw new InvalidOperationException("Missing island reference survey.");
    internal static CoastSurveyDefinition FormerDefinition => GD.Load<CoastSurveyDefinition>("res://tests/shared/former_watch/survey.tres")
        ?? throw new InvalidOperationException("Missing the former south bay reference survey.");

    internal static CoastalBathymetry LoadFormer() => new(FormerDefinition);
    // These probes were surveyed before the former station expanded its outlying cliffs in 55926da.
    private static CoastSurveyDefinition SouthBay => GD.Load<CoastSurveyDefinition>(
        "res://tests/shared/former_watch/south_bay_bathymetry.tres")
        ?? throw new InvalidOperationException("Missing the historical south bay bathymetry.");
    internal static CoastalBathymetry LoadSouthBay() => new(SouthBay);

    internal static CoastSurveyDefinition SouthBayStation()
    {
        var station = (CoastSurveyDefinition)FormerDefinition.Duplicate();
        var bay = SouthBay;
        station.Soundings = bay.Soundings;
        station.ShoreDistance = bay.ShoreDistance;
        return station;
    }

    public static CoastalBathymetry Load() => new(Definition);
}
