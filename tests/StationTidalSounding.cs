using Godot;
using System;

internal readonly record struct StationTidalSounding(float Bed, float Sill, float RetainedDepth)
{
    private const float SurveyToleranceMeters = 0.002f;

    internal void Check(CoastSurveyDefinition survey, Vector2 position, string landmark)
    {
        ArgumentNullException.ThrowIfNull(survey);
        var grid = survey.TidalGrid ?? throw new InvalidOperationException($"{landmark} requires a tidal grid.");
        if (survey.TidalTerrain == null || survey.TidalBarriers == null)
            throw new InvalidOperationException($"{landmark} requires a surveyed bed and barriers.");
        var bounds = grid.Bounds;
        if (!bounds.HasPoint(position))
            throw new InvalidOperationException($"{landmark} at {position} is outside the tidal survey.");
        var cell = (Vector2I)((position - bounds.Position) / grid.CellMeters).Floor();
        var barrier = survey.TidalBarriers.GetPixelv(cell);
        RequireHeight(survey.TidalTerrain.GetPixelv(cell).R, Bed, $"{landmark} bed");
        RequireHeight(barrier.R, Sill, $"{landmark} sill");
        RequireHeight(barrier.G, RetainedDepth, $"{landmark} retained depth");
    }

    internal static void RequireHeight(float actual, float expected, string name)
    {
        if (!float.IsFinite(actual) || Mathf.Abs(actual - expected) > SurveyToleranceMeters)
            throw new InvalidOperationException($"{name} measured {actual:F4} m, expected {expected:F4} m.");
    }
}
