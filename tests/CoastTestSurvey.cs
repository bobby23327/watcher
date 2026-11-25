using Godot;
using System;

internal static class CoastTestSurvey
{
    public static CoastSurveyDefinition Definition => GD.Load<CoastSurveyDefinition>("res://world/weather/island_survey.tres")
        ?? throw new InvalidOperationException("Missing island reference survey.");
    public static CoastalBathymetry Load() => new(Definition);
}
